using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;
using static PropertyManagement.Services.InvariantText;

namespace PropertyManagement.Services;

/// <summary>
/// Makes one invoice a month for each lease: what the lease says is due, and any utility bills that were not invoiced yet.
/// </summary>
public interface IInvoiceService
{
    /// <summary>Invoices every lease for a month. Safe to run again: a lease that has its invoice is left alone.</summary>
    Task<Result<InvoiceRunResponse>> RunAsync(InvoiceRunRequest request, CancellationToken cancellationToken);

    Task<Result<InvoiceResponse>> CreateAsync(Guid leaseId, InvoiceRequest request, CancellationToken cancellationToken);

    /// <summary>For a mistake. Payments stay on the lease, and the right invoice can then be made.</summary>
    Task<Result<InvoiceResponse>> VoidAsync(Guid invoiceId, string? reason, CancellationToken cancellationToken);

    Task<Result<InvoiceResponse>> GetAsync(Guid invoiceId, CancellationToken cancellationToken);

    Task<Page<InvoiceSummary>> SearchAsync(InvoiceSearch search, PageRequest page, CancellationToken cancellationToken);
}

public sealed class InvoiceService(
    IInvoiceRepository invoices,
    ILeaseRepository leases,
    IUtilityBillRepository utilityBills,
    IPropertyRepository properties,
    LeaseAccountReader accounts,
    ICurrentOrganization organization,
    Voiding voiding,
    TimeProvider clock) : IInvoiceService
{
    /// <summary>Keeps a run from loading every client record at once.</summary>
    private const int LeasesAtOnce = 500;

    private static readonly Error NotFound = Error.NotFound("invoice.not_found", "This invoice was not found.");

    public async Task<Result<InvoiceRunResponse>> RunAsync(InvoiceRunRequest request, CancellationToken cancellationToken)
    {
        if (request.PropertyId is { } propertyId && await properties.FindAsync(propertyId, cancellationToken) is null)
        {
            return PropertyService.NotFound;
        }

        var check = new Validation();
        var month = ReadMonth(check, request.Month);
        if (check.Failed)
        {
            return check.ToError();
        }

        // Everything is worked out before anything is saved. Leases that ended may still owe for their last month.
        var started = await leases.ListSignedAsync(request.PropertyId, new DateRange(DateOnly.MinValue, Months.EndOf(month)), cancellationToken);
        List<Invoice> drafts = [];
        var (alreadyMade, nothingToCharge) = (0, 0);
        foreach (var group in started.OrderBy(lease => lease.Number).Chunk(LeasesAtOnce))
        {
            var leaseIds = group.Select(lease => lease.Id).ToHashSet();
            var earlier = (await invoices.ListForLeasesAsync(leaseIds, cancellationToken)).ToLookup(invoice => invoice.LeaseId);
            var bills = (await utilityBills.ListForLeasesAsync(leaseIds, cancellationToken)).ToLookup(bill => bill.LeaseId);
            foreach (var lease in group)
            {
                var (existing, draft) = Draft(lease, month, [.. earlier[lease.Id]], [.. bills[lease.Id]]);
                if (draft is not null)
                {
                    drafts.Add(draft);
                }
                else if (existing is not null)
                {
                    alreadyMade++;
                }
                else if (lease.IsOpenOn(month))
                {
                    nothingToCharge++;
                }
            }
        }

        List<Invoice> made = [];
        foreach (var draft in drafts)
        {
            if (await invoices.AddUnlessMadeAsync(draft, cancellationToken) is null)
            {
                made.Add(draft);
            }
            else
            {
                alreadyMade++;
            }
        }

        return new InvoiceRunResponse(month, await SummarizeAsync(made, cancellationToken), alreadyMade, nothingToCharge);
    }

    public async Task<Result<InvoiceResponse>> CreateAsync(Guid leaseId, InvoiceRequest request, CancellationToken cancellationToken)
    {
        var found = await leases.FindSignedAsync(leaseId, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        var lease = found.Value;
        var check = new Validation();
        var month = ReadMonth(check, request.Month);
        check.Check(
            check.Failed || month >= Months.StartOf(lease.StartsOn), nameof(request.Month), Text($"The lease starts on {lease.StartsOn:d MMMM yyyy}."));
        if (check.Failed)
        {
            return check.ToError();
        }

        var (existing, draft) = Draft(
            lease, month, await invoices.ListForLeaseAsync(leaseId, cancellationToken), await utilityBills.ListForLeaseAsync(leaseId, cancellationToken));
        if (draft is not null)
        {
            existing = await invoices.AddUnlessMadeAsync(draft, cancellationToken);
            if (existing is null)
            {
                return await DescribeAsync(draft, cancellationToken);
            }
        }

        return existing is null
            ? Error.Conflict("invoice.nothing_to_charge", Text($"{lease.Reference} has nothing to pay in {month:MMMM yyyy}."))
            : Error.Conflict(
                "invoice.already_made", Text($"{lease.Reference} already has {existing.Reference} for {month:MMMM yyyy}. To correct it, void it and make it again."));
    }

    public async Task<Result<InvoiceResponse>> VoidAsync(Guid invoiceId, string? reason, CancellationToken cancellationToken)
    {
        if (await invoices.FindAsync(invoiceId, cancellationToken) is not { } invoice)
        {
            return NotFound;
        }

        if (invoice.Voided is not null)
        {
            return Error.Conflict("invoice.already_voided", "This invoice is void.");
        }

        var account = await accounts.ReadAsync(invoice.LeaseId, cancellationToken);
        if (account.FindCharges(invoiceId).SelectMany(charge => charge.WriteOffs).FirstOrDefault() is { } use)
        {
            return Error.Conflict("invoice.has_write_off", $"Some of this invoice was written off with {use.WriteOff.Reference}. Void that first.");
        }

        if (voiding.Apply(invoice, reason) is { } problem)
        {
            return problem;
        }

        await invoices.SaveAsync(invoice, cancellationToken);
        return await DescribeAsync(invoice, cancellationToken);
    }

    public async Task<Result<InvoiceResponse>> GetAsync(Guid invoiceId, CancellationToken cancellationToken) =>
        await invoices.FindAsync(invoiceId, cancellationToken) is { } invoice ? await DescribeAsync(invoice, cancellationToken) : NotFound;

    public async Task<Page<InvoiceSummary>> SearchAsync(InvoiceSearch search, PageRequest page, CancellationToken cancellationToken)
    {
        var found = await invoices.SearchAsync(search, page, cancellationToken);
        return new(await SummarizeAsync(found.Items, cancellationToken), found.Number, found.Size, found.TotalCount);
    }

    /// <summary>Returns the invoice the lease already has for the month, or a new one, or neither if nothing is due.</summary>
    /// <param name="earlier">Every invoice of the lease.</param>
    /// <param name="bills">Every utility bill of the lease.</param>
    private (Invoice? Existing, Invoice? Draft) Draft(Lease lease, DateOnly month, IReadOnlyList<Invoice> earlier, IReadOnlyList<UtilityBill> bills)
    {
        if (earlier.FirstOrDefault(invoice => invoice.Month == month) is { } existing)
        {
            return (existing, null);
        }

        var due = RentCalculator.GetBill(lease, month);
        var invoiced = earlier.SelectMany(invoice => invoice.Lines).Select(line => line.UtilityBillId).ToHashSet();

        // A set amount that was billed by hand takes the place of the one in the lease, so nobody pays it twice.
        var fromLease = due.Lines.Where(line => !bills.Any(bill => !bill.IsMetered && line.IsFor(bill.ChargeTypeId, bill.Month)));
        var fromBills = bills
            .Where(bill => !invoiced.Contains(bill.Id) && (bill.IsMetered ? bill.Month < month : bill.Month <= month))
            .OrderBy(bill => bill.Month)
            .ThenBy(bill => bill.ChargeName)
            .Select(ToLine);
        var draft = new Invoice
        {
            OrganizationId = organization.Id,
            LeaseId = lease.Id,
            LeaseReference = lease.Reference!,
            PropertyId = lease.PropertyId,
            Rooms = lease.Units.ConvertAll(unit => unit.Name),
            Tenants = [.. due.Tenants],
            Month = month,
            IssuedOn = organization.Today,
            DueOn = due.DueOn,
            CurrencyCode = lease.CurrencyCode,
            Lines = [.. fromLease, .. fromBills],
            CreatedAt = clock.GetUtcNow(),
        };
        return (null, draft.Total > 0 ? draft : null);
    }

    private static InvoiceLine ToLine(UtilityBill bill) => new(bill.ChargeTypeId, bill.ChargeName, bill.Month, Months.EndOf(bill.Month), bill.Total)
    {
        UtilityBillId = bill.Id,
        Room = bill.UnitNumber,
        Used = bill.Used,
        UnitOfMeasure = bill.UnitOfMeasure,
        PricePerUnit = bill.IsMetered ? bill.Price : null,
    };

    private DateOnly ReadMonth(Validation check, DateOnly? month)
    {
        var nextMonth = Months.StartOf(organization.Today).AddMonths(1);
        check.Required(nameof(InvoiceRequest.Month), month);
        check.Check(!(month > Months.EndOf(nextMonth)), nameof(InvoiceRequest.Month), Text($"It is too early. The latest month that can be invoiced now is {nextMonth:MMMM yyyy}."));
        return Months.StartOf(month ?? nextMonth);
    }

    private async Task<InvoiceResponse> DescribeAsync(Invoice invoice, CancellationToken cancellationToken) =>
        InvoiceResponse.From(invoice, await accounts.ReadAsync(invoice.LeaseId, cancellationToken), organization.Today);

    private async Task<IReadOnlyList<InvoiceSummary>> SummarizeAsync(IReadOnlyList<Invoice> found, CancellationToken cancellationToken)
    {
        var byLease = await accounts.ReadAsync(found.Select(invoice => invoice.LeaseId), cancellationToken);
        var today = organization.Today;
        return [.. found.Select(invoice => InvoiceSummary.From(invoice, byLease[invoice.LeaseId], today))];
    }
}
