using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;
using static PropertyManagement.Services.InvariantText;

namespace PropertyManagement.Services;

public interface ILeaseService
{
    /// <summary>Starts a draft. It holds no room until it is recorded as signed.</summary>
    Task<Result<LeaseResponse>> CreateAsync(LeaseRequest request, CancellationToken cancellationToken);

    /// <summary>Replaces everything in a draft.</summary>
    Task<Result<LeaseResponse>> UpdateAsync(Guid leaseId, LeaseRequest request, CancellationToken cancellationToken);

    /// <summary>Records that the tenant signed. Signing itself happens on paper, outside the system.</summary>
    Task<Result<LeaseResponse>> MarkSignedAsync(Guid leaseId, DateOnly? signedOn, CancellationToken cancellationToken, int? version = null);

    /// <summary>Adds a new version to a signed lease, for a renewal or any other change.</summary>
    Task<Result<LeaseResponse>> ChangeAsync(Guid leaseId, LeaseChangeRequest request, CancellationToken cancellationToken);

    /// <summary>Voids the latest change, if it has not started. The terms before it then carry on.</summary>
    Task<Result<LeaseResponse>> VoidChangeAsync(Guid leaseId, string? reason, CancellationToken cancellationToken);

    /// <summary>Approves or declines the next rent increase in the contract. Rent never goes up without this.</summary>
    Task<Result<LeaseResponse>> DecideRentIncreaseAsync(Guid leaseId, RentIncreaseDecision decision, CancellationToken cancellationToken);

    /// <summary>Sets the tenant's last day, which may be in the future. Can be moved until it has passed.</summary>
    Task<Result<LeaseResponse>> EndAsync(Guid leaseId, EndLeaseRequest request, CancellationToken cancellationToken);

    /// <summary>Takes back an end that has not come yet, because the tenant is staying.</summary>
    Task<Result<LeaseResponse>> ContinueAsync(Guid leaseId, CancellationToken cancellationToken);

    /// <summary>For a lease that should never have been entered. Refused while it has bills, invoices or payments.</summary>
    Task<Result<LeaseResponse>> VoidAsync(Guid leaseId, string? reason, CancellationToken cancellationToken);

    Task<Result<LeaseResponse>> GetAsync(Guid leaseId, CancellationToken cancellationToken);

    Task<Page<LeaseSummary>> SearchAsync(LeaseSearch search, PageRequest page, CancellationToken cancellationToken);
}

public sealed class LeaseService(
    ILeaseRepository leases,
    LeaseTermsReader reader,
    IPropertyRepository properties,
    IUtilityBillRepository bills,
    IInvoiceRepository invoices,
    IPaymentRepository payments,
    ICurrentOrganization organization,
    Voiding voiding,
    TimeProvider clock) : ILeaseService
{
    /// <summary>How long before a rent increase it can be decided. Stops one click too many from deciding next year's as well.</summary>
    private const int MonthsAhead = 3;

    internal static readonly Error NotFound = Error.NotFound("lease.not_found", "This lease was not found.");

    internal static readonly Error AlreadyVoided = Error.Conflict("lease.already_voided", "This lease is void.");

    internal static readonly Error NotSigned = Error.Conflict("lease.not_signed", "This lease is still a draft. Record it as signed first.");

    private static readonly Error HasEnded = Error.Conflict("lease.has_ended", "This lease has ended.");

    public Task<Result<LeaseResponse>> CreateAsync(LeaseRequest request, CancellationToken cancellationToken) =>
        ApplyAsync(new Lease { OrganizationId = organization.Id, CreatedAt = clock.GetUtcNow() }, request, cancellationToken);

    public Task<Result<LeaseResponse>> UpdateAsync(Guid leaseId, LeaseRequest request, CancellationToken cancellationToken) =>
        WithAsync(leaseId, async lease => lease.SignedOn is null
            ? await ApplyAsync(lease, request, cancellationToken)
            : Error.Conflict("lease.already_signed", "This lease is signed. Add a change to it instead."), cancellationToken, request.Version);

    public Task<Result<LeaseResponse>> MarkSignedAsync(Guid leaseId, DateOnly? signedOn, CancellationToken cancellationToken, int? version = null) =>
        WithAsync(leaseId, async lease =>
        {
            if (lease.SignedOn is not null)
            {
                return Error.Conflict("lease.already_signed", "This lease is already signed.");
            }

            if (await properties.FindLockAsync(lease.PropertyId, cancellationToken) is { } locked)
            {
                return locked;
            }

            // Rooms and tenants may have changed since the draft was made.
            var terms = lease.Terms[0];
            var check = new Validation();
            (_, lease.Units) = await reader.ReadUnitsAsync(
                check, [.. lease.Units.Select(unit => new LeaseUnitRequest(unit.UnitId, unit.UnitSpaceId))], cancellationToken);
            terms.Tenants = await reader.ReadTenantsAsync(check, [.. terms.Tenants.Select(tenant => tenant.PartyId)], cancellationToken);
            terms.SignedOn = ReadSignedOn(check, signedOn);
            if (check.Failed)
            {
                return check.ToError();
            }

            lease.SignedOn = terms.SignedOn;
            return await SaveAsync(lease, cancellationToken);
        }, cancellationToken, version);

    public Task<Result<LeaseResponse>> ChangeAsync(Guid leaseId, LeaseChangeRequest request, CancellationToken cancellationToken) =>
        WithOpenAsync(leaseId, async lease =>
        {
            var latest = lease.GetLatestTerms();
            var today = organization.Today;
            var check = new Validation();
            check.Required(nameof(request.EffectiveFrom), request.EffectiveFrom);
            check.Check(
                !(request.EffectiveFrom < Months.StartOf(today)),
                nameof(request.EffectiveFrom), "A change can start this month or later, not in a month that has passed.");
            check.Check(
                !(request.EffectiveFrom <= latest.EffectiveFrom), nameof(request.EffectiveFrom),
                Text($"Enter a day after {latest.EffectiveFrom:d MMMM yyyy}, when the latest terms start."));
            check.Check(!(request.EffectiveFrom > lease.LastDay), nameof(request.EffectiveFrom), "The lease ends before this day.");
            check.Check(
                request.EffectiveFrom is null or { Day: 1 } || !(latest.ChargePartMonthsInFull || request.ChargePartMonthsInFull),
                nameof(request.EffectiveFrom), "This lease charges whole months, so a change must start on the first day of one.");
            var reason = check.Required(nameof(request.Reason), request.Reason, 300);
            var signedOn = ReadSignedOn(check, request.SignedOn);
            var charges = await reader.ReadChargesAsync(check, request.Charges, latest.Charges, cancellationToken);
            var terms = await reader.ReadTermsAsync(
                check, request, lease.Terms.Count + 1, request.EffectiveFrom ?? today, reason, charges, cancellationToken);
            if (check.Failed)
            {
                return check.ToError();
            }

            terms.SignedOn = signedOn;
            return await AddTermsAsync(lease, terms, cancellationToken);
        }, cancellationToken, request.Version);

    public Task<Result<LeaseResponse>> VoidChangeAsync(Guid leaseId, string? reason, CancellationToken cancellationToken) =>
        WithOpenAsync(leaseId, async lease =>
        {
            var latest = lease.GetLatestTerms();
            if (latest.Version == 1 || latest.EffectiveFrom <= organization.Today)
            {
                return Error.Conflict("lease.no_change_to_void", "There is no change that has not started yet. Add another change instead.");
            }

            if (voiding.Apply(latest, reason) is { } problem)
            {
                return problem;
            }

            return await SaveAsync(lease, cancellationToken);
        }, cancellationToken);

    public Task<Result<LeaseResponse>> DecideRentIncreaseAsync(
        Guid leaseId, RentIncreaseDecision decision, CancellationToken cancellationToken) =>
        WithOpenAsync(leaseId, async lease =>
        {
            var latest = lease.GetLatestTerms();
            if (latest.RentIncrease is not { } increase)
            {
                return Error.Conflict("lease.no_rent_increase", "This lease has no rent increase to decide.");
            }

            var today = organization.Today;
            if (increase.NextOn > today.AddMonths(MonthsAhead))
            {
                return Error.Conflict(
                    "lease.rent_increase_too_early",
                    Text($"The next increase is on {increase.NextOn:d MMMM yyyy}. It can be decided from {MonthsAhead} months before."));
            }

            var check = new Validation();
            var note = check.Optional(nameof(decision.Note), decision.Note, 200);
            if (check.Failed)
            {
                return check.ToError();
            }

            // Approved late, it starts next month. The tenant is not charged for the months in between.
            var effectiveFrom = increase.NextOn >= today ? increase.NextOn : Months.StartOf(today).AddMonths(1);
            if (effectiveFrom <= latest.EffectiveFrom || effectiveFrom > lease.LastDay)
            {
                return Error.Conflict(
                    "lease.rent_increase_does_not_fit",
                    Text($"This would start on {effectiveFrom:d MMMM yyyy}, but the lease ends or changes around then. Add a change to the lease instead."));
            }

            var rent = latest.GetRent();
            var size = Text($"{increase.Value:0.##}{(increase.Kind == AdjustmentKind.Percentage ? "%" : $" {lease.CurrencyCode}")}");
            return await AddTermsAsync(
                lease,
                latest with
                {
                    Version = lease.Terms.Count + 1,
                    EffectiveFrom = effectiveFrom,
                    SignedOn = today,
                    Reason = $"Rent increase of {size} {(decision.Approve ? "approved" : "declined")}{(note is null ? "" : $": {note}")}",
                    Charges = [.. latest.Charges.Select(charge => charge == rent && decision.Approve ? rent with { Amount = increase.ApplyTo(rent.Amount) } : charge)],
                    RentIncrease = increase.EveryMonths is { } months ? increase with { NextOn = increase.NextOn.AddMonths(months) } : null,
                },
                cancellationToken);
        }, cancellationToken, decision.Version);

    public Task<Result<LeaseResponse>> EndAsync(Guid leaseId, EndLeaseRequest request, CancellationToken cancellationToken) =>
        WithOpenAsync(leaseId, async lease =>
        {
            var check = new Validation();
            check.Required(nameof(request.LastDay), request.LastDay);
            check.Check(!(request.LastDay < lease.StartsOn), nameof(request.LastDay), "The last day cannot be before the lease starts.");
            var reason = check.Optional(nameof(request.Reason), request.Reason, 300);
            if (check.Failed)
            {
                return check.ToError();
            }

            if ((await bills.ListForLeaseAsync(lease.Id, cancellationToken)).Any(bill => bill.Month > request.LastDay))
            {
                return Error.Conflict("lease.billed_after_last_day", "The tenant was already billed for a later month. Void those bills first.");
            }

            (lease.LastDay, lease.EndReason) = (request.LastDay, reason);
            return await SaveAsync(lease, cancellationToken);
        }, cancellationToken, request.Version);

    public Task<Result<LeaseResponse>> ContinueAsync(Guid leaseId, CancellationToken cancellationToken) =>
        WithOpenAsync(leaseId, async lease =>
        {
            if (lease.LastDay is null)
            {
                return Error.Conflict("lease.not_ending", "This lease has no last day.");
            }

            (lease.LastDay, lease.EndReason) = (null, null);
            return await SaveAsync(lease, cancellationToken);
        }, cancellationToken);

    public Task<Result<LeaseResponse>> VoidAsync(Guid leaseId, string? reason, CancellationToken cancellationToken) =>
        WithAsync(leaseId, async lease =>
        {
            if ((await bills.ListForLeaseAsync(lease.Id, cancellationToken)).Count > 0)
            {
                return Error.Conflict("lease.has_bills", "The tenant was already billed under this lease. Void those bills first, or end the lease instead.");
            }

            if ((await invoices.ListForLeaseAsync(lease.Id, cancellationToken)).Count > 0
                || (await payments.ListForLeaseAsync(lease.Id, cancellationToken)).Count > 0)
            {
                return Error.Conflict("lease.has_invoices", "This lease has invoices or payments. Void those first, or end the lease instead.");
            }

            if (voiding.Apply(lease, reason) is { } problem)
            {
                return problem;
            }

            return await SaveAsync(lease, cancellationToken);
        }, cancellationToken);

    public async Task<Result<LeaseResponse>> GetAsync(Guid leaseId, CancellationToken cancellationToken) =>
        await leases.FindAsync(leaseId, cancellationToken) is { } lease ? LeaseResponse.From(lease, organization.Today) : NotFound;

    public async Task<Page<LeaseSummary>> SearchAsync(LeaseSearch search, PageRequest page, CancellationToken cancellationToken)
    {
        var today = organization.Today;
        return (await leases.SearchAsync(search, page, cancellationToken)).Map(lease => LeaseSummary.From(lease, today));
    }

    private async Task<Result<LeaseResponse>> ApplyAsync(Lease lease, LeaseRequest request, CancellationToken cancellationToken)
    {
        var check = new Validation();
        check.Required(nameof(request.StartsOn), request.StartsOn);
        var startsOn = request.StartsOn ?? organization.Today;
        var (propertyId, rooms) = await reader.ReadUnitsAsync(check, request.Units, cancellationToken);
        var (charges, listCurrency) = request.Charges is null && !check.Failed
            ? await reader.ReadPriceListAsync(check, rooms, startsOn, cancellationToken)
            : (await reader.ReadChargesAsync(check, request.Charges ?? [], [], cancellationToken), null);
        var currencyCode = reader.ReadCurrency(check, request.CurrencyCode, listCurrency);
        var terms = await reader.ReadTermsAsync(check, request, version: 1, startsOn, reason: null, charges, cancellationToken);
        if (check.Failed)
        {
            return check.ToError();
        }

        if (await properties.FindLockAsync(propertyId, cancellationToken) is { } locked)
        {
            return locked;
        }

        (lease.PropertyId, lease.Units, lease.StartsOn, lease.CurrencyCode, lease.Terms) = (propertyId, rooms, startsOn, currencyCode, [terms]);
        return await SaveAsync(lease, cancellationToken);
    }

    private async Task<Result<LeaseResponse>> AddTermsAsync(Lease lease, LeaseTerms terms, CancellationToken cancellationToken)
    {
        lease.Terms.Add(terms);
        return await SaveAsync(lease, cancellationToken);
    }

    private DateOnly ReadSignedOn(Validation check, DateOnly? signedOn)
    {
        check.Check(!(signedOn > organization.Today), nameof(SignLeaseRequest.SignedOn), "This day has not come yet.");
        return signedOn ?? organization.Today;
    }

    /// <summary>
    /// Returns why a lease cannot be saved if it would contradict what the tenant was already charged, such as a last day in
    /// the middle of a month that was invoiced in full. That has to be voided first, so that the right amount can be charged.
    /// </summary>
    private async Task<Error?> FindContradictionAsync(Lease changed, CancellationToken cancellationToken)
    {
        if (await leases.FindAsync(changed.Id, cancellationToken) is not { } stored)
        {
            return null;
        }

        // A bill keeps the price it was made with, so other terms must not apply to its month.
        if ((await bills.ListForLeaseAsync(changed.Id, cancellationToken))
            .Any(bill => stored.GetTermsOn(bill.Month).Version != changed.GetTermsOn(bill.Month).Version))
        {
            return Error.Conflict("lease.already_billed", "The tenant was already billed for a month from this day on. Void those bills first, or start later.");
        }

        return (await invoices.ListForLeaseAsync(changed.Id, cancellationToken))
            .OrderBy(invoice => invoice.Month)
            .FirstOrDefault(invoice => !RentCalculator.GetBill(stored, invoice.Month).Matches(RentCalculator.GetBill(changed, invoice.Month))) is { } wrong
            ? Error.Conflict(
                "lease.already_invoiced",
                Text($"{wrong.Reference} for {wrong.Month:MMMM yyyy} would no longer be right. Void it, make this change, then make the invoice again. Payments are kept."))
            : null;
    }

    /// <summary>Every change is saved here. A draft holds no room, so it cannot clash with another lease.</summary>
    private async Task<Result<LeaseResponse>> SaveAsync(Lease lease, CancellationToken cancellationToken)
    {
        if (await FindContradictionAsync(lease, cancellationToken) is { } contradiction)
        {
            return contradiction;
        }

        if (!lease.HoldsRooms)
        {
            await leases.SaveAsync(lease, cancellationToken);
        }
        else if (await leases.SaveUnlessTakenAsync(lease, cancellationToken) is { } taken)
        {
            var until = taken.LastDay is { } lastDay ? Text($"until {lastDay:d MMMM yyyy}") : "with no last day yet";
            return Error.Conflict(
                "lease.room_taken",
                Text($"{string.Join(", ", taken.Units.Select(unit => unit.Name))} is let from {taken.StartsOn:d MMMM yyyy} {until} ({taken.Reference}). End that lease first, or choose other days."));
        }

        return LeaseResponse.From(lease, organization.Today);
    }

    private async Task<Result<LeaseResponse>> WithOpenAsync(
        Guid leaseId, Func<Lease, Task<Result<LeaseResponse>>> change, CancellationToken cancellationToken, int? version = null)
    {
        var found = await leases.FindSignedAsync(leaseId, cancellationToken);
        return !found.IsSuccess ? found.Error
            : !found.Value.IsOpenOn(organization.Today) ? HasEnded
            : await properties.FindLockAsync(found.Value.PropertyId, cancellationToken) is { } locked ? locked
            : found.Value.ChangedSince(version) ? Versions.Changed
            : await change(found.Value);
    }

    private async Task<Result<LeaseResponse>> WithAsync(
        Guid leaseId, Func<Lease, Task<Result<LeaseResponse>>> change, CancellationToken cancellationToken, int? version = null)
    {
        if (await leases.FindAsync(leaseId, cancellationToken) is not { } lease)
        {
            return NotFound;
        }

        return lease.Voided is not null ? AlreadyVoided
            : lease.ChangedSince(version) ? Versions.Changed
            : await change(lease);
    }
}
