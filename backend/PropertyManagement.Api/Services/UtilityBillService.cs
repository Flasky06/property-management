using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;
using static PropertyManagement.Services.InvariantText;

namespace PropertyManagement.Services;

/// <summary>
/// Bills a room for water, electricity, garbage collection and the like. With a meter, the total is what was used
/// times the price per unit. Without one, it is the set price. Prices come from the tenant's lease.
/// </summary>
public interface IUtilityBillService
{
    Task<Result<UtilityBillResponse>> CreateAsync(Guid unitId, UtilityBillRequest request, CancellationToken cancellationToken);

    /// <summary>For a mistake. The right bill can then be entered.</summary>
    Task<Result<UtilityBillResponse>> VoidAsync(Guid billId, string? reason, CancellationToken cancellationToken);

    Task<Page<UtilityBillResponse>> SearchAsync(UtilityBillSearch search, PageRequest page, CancellationToken cancellationToken);
}

public sealed class UtilityBillService(
    IUtilityBillRepository bills,
    IInvoiceRepository invoices,
    IUnitRepository units,
    IPropertyRepository properties,
    IChargeTypeRepository chargeTypes,
    IListPriceService prices,
    ILeaseRepository leases,
    ICurrentOrganization organization,
    Voiding voiding,
    TimeProvider clock) : IUtilityBillService
{
    private const decimal ReadingLimit = 1_000_000_000;

    public async Task<Result<UtilityBillResponse>> CreateAsync(
        Guid unitId, UtilityBillRequest request, CancellationToken cancellationToken)
    {
        if (await units.FindAsync(unitId, cancellationToken) is not { } unit)
        {
            return UnitService.NotFound;
        }

        if (await properties.FindLockAsync(unit.PropertyId, cancellationToken) is { } locked)
        {
            return locked;
        }

        if (unit.OperationalStatus == OperationalStatus.Retired)
        {
            return Error.Conflict("unit.retired", "This unit is retired.");
        }

        var charge = await chargeTypes.FindAsync(request.ChargeTypeId, cancellationToken);
        var isMetered = charge is { IsMetered: true };
        var check = new Validation();
        check.Check(
            charge is
            {
                IsActive: true,
                Category: not (ChargeCategory.BaseRent or ChargeCategory.SecurityDeposit),
                Calculation: ChargeCalculation.Fixed or ChargeCalculation.Usage,
            },
            nameof(request.ChargeTypeId), "Choose an active utility or other charge. Rent and deposits are billed from the lease.");
        check.Required(nameof(request.Month), request.Month);
        if (check.Failed)
        {
            return check.ToError();
        }

        var month = Months.StartOf(request.Month!.Value);
        var thisMonth = Months.StartOf(organization.Today);
        check.Check(
            month <= (isMetered ? thisMonth : thisMonth.AddMonths(1)), nameof(request.Month), "It is too early to bill this month.");

        var lease = await FindLeaseAsync(check, unit, month, isMetered, request.LeaseId, cancellationToken);
        var earlier = await bills.ListAsync(unitId, charge!.Id, cancellationToken);
        var last = isMetered ? earlier.LastOrDefault() : null;
        var isFirstForTenant = lease is not null && !earlier.Any(bill => bill.LeaseId == lease.Id);
        var previousReading = isMetered ? ReadMeter(check, request, last, isFirstForTenant) : null;
        check.Check(
            isMetered || (request.Reading is null && request.PreviousReading is null && !request.MeterReplaced),
            nameof(request.Reading), $"{charge.Name} is a set amount, so it has no reading.");
        if (check.Failed)
        {
            return check.ToError();
        }

        if (last?.Month > month)
        {
            return Error.Conflict(
                "utility_bill.out_of_order", Text($"{charge.Name} was already billed for {last.Month:MMMM yyyy}. Void that bill first."));
        }

        // A meter needs no such rule, because each bill starts where the last one stopped.
        if (!isMetered && earlier.Any(bill => bill.Month == month && bill.LeaseId == lease?.Id))
        {
            return Error.Conflict("utility_bill.already_billed", Text($"{charge.Name} was already billed for {month:MMMM yyyy}."));
        }

        if (!isMetered && lease is not null
            && await FindInvoiceAsync(lease.Id, line => line.IsFor(charge.Id, month), cancellationToken) is { } charged)
        {
            return Error.Conflict("utility_bill.already_billed", Text($"{charge.Name} for {month:MMMM yyyy} is already on {charged.Reference}."));
        }

        var price = lease is null
            ? await FindListPriceAsync(unitId, charge, month, cancellationToken)
            : FindLeasePrice(lease, charge, month);
        if (!price.IsSuccess)
        {
            return price.Error;
        }

        var created = new UtilityBill
        {
            OrganizationId = organization.Id,
            PropertyId = unit.PropertyId,
            UnitId = unitId,
            UnitNumber = unit.UnitNumber,
            LeaseId = lease?.Id,
            ChargeTypeId = charge.Id,
            ChargeName = charge.Name,
            Month = month,
            PreviousReading = previousReading,
            Reading = request.Reading,
            UnitOfMeasure = charge.UnitOfMeasure,
            Price = price.Value.Amount,
            CurrencyCode = price.Value.CurrencyCode,
            CreatedAt = clock.GetUtcNow(),
        };
        await bills.SaveAsync(created, cancellationToken);
        return UtilityBillResponse.From(created);
    }

    public async Task<Result<UtilityBillResponse>> VoidAsync(Guid billId, string? reason, CancellationToken cancellationToken)
    {
        if (await bills.FindAsync(billId, cancellationToken) is not { } bill)
        {
            return Error.NotFound("utility_bill.not_found", "This bill was not found.");
        }

        if (bill.Voided is not null)
        {
            return Error.Conflict("utility_bill.already_voided", "This bill is void.");
        }

        // The later bill starts from this one's reading, so it would be wrong too.
        if (bill.IsMetered && (await bills.ListAsync(bill.UnitId, bill.ChargeTypeId, cancellationToken))[^1].Id != bill.Id)
        {
            return Error.Conflict("utility_bill.has_later_bill", "A later bill starts from this reading. Void that one first.");
        }

        if (bill.LeaseId is { } leaseId
            && await FindInvoiceAsync(leaseId, line => line.UtilityBillId == billId, cancellationToken) is { } invoice)
        {
            return Error.Conflict("utility_bill.on_invoice", $"This bill is on {invoice.Reference}. Void that invoice first.");
        }

        if (voiding.Apply(bill, reason) is { } problem)
        {
            return problem;
        }

        await bills.SaveAsync(bill, cancellationToken);
        return UtilityBillResponse.From(bill);
    }

    public async Task<Page<UtilityBillResponse>> SearchAsync(
        UtilityBillSearch search, PageRequest page, CancellationToken cancellationToken) =>
        (await bills.SearchAsync(search, page, cancellationToken)).Map(UtilityBillResponse.From);

    private async Task<Invoice?> FindInvoiceAsync(Guid leaseId, Predicate<InvoiceLine> hasLine, CancellationToken cancellationToken) =>
        (await invoices.ListForLeaseAsync(leaseId, cancellationToken)).FirstOrDefault(invoice => invoice.Lines.Exists(hasLine));

    /// <summary>Finds whose bill this is. An empty room has nobody.</summary>
    private async Task<Lease?> FindLeaseAsync(
        Validation check, Unit unit, DateOnly month, bool isMetered, Guid? leaseId, CancellationToken cancellationToken)
    {
        // One meter for a room let by bed measures everyone in it, so its bill belongs to no single tenant.
        if (isMetered && unit.LettingMode == LettingMode.BySpace)
        {
            check.Check(leaseId is null, nameof(UtilityBillRequest.LeaseId), $"The beds in {unit.UnitNumber} share this meter. Leave this empty.");
            return null;
        }

        var days = new DateRange(month, Months.EndOf(month));
        var found = (await leases.ListSignedForUnitAsync(unit.Id, cancellationToken)).Where(lease => lease.GetDays().Overlaps(days)).ToList();
        if (leaseId is not null)
        {
            var chosen = found.Find(lease => lease.Id == leaseId);
            check.Check(chosen is not null, nameof(UtilityBillRequest.LeaseId), Text($"This lease did not cover {unit.UnitNumber} in {month:MMMM yyyy}."));
            return chosen;
        }

        check.Check(
            found.Count <= 1, nameof(UtilityBillRequest.LeaseId),
            Text($"{found.Count} leases covered {unit.UnitNumber} in {month:MMMM yyyy}. Choose whose bill this is."));
        return found.FirstOrDefault();
    }

    private static Result<(decimal Amount, string CurrencyCode)> FindLeasePrice(Lease lease, ChargeType charge, DateOnly month)
    {
        var agreed = lease.GetTermsOn(month).Charges.Find(agreed => agreed.ChargeTypeId == charge.Id);
        return agreed is null
            ? Error.Conflict("utility_bill.not_in_lease", $"{lease.Reference} has no price for {charge.Name}. Add it to the lease first.")
            : !charge.IsMetered && agreed.EveryMonths != 1
            ? Error.Conflict("utility_bill.not_monthly", $"{charge.Name} is not a monthly charge in {lease.Reference}.")
            : (agreed.Amount, lease.CurrencyCode);
    }

    /// <summary>An empty room still needs its meter read, so that the next tenant does not pay for that usage.</summary>
    private async Task<Result<(decimal Amount, string CurrencyCode)>> FindListPriceAsync(
        Guid unitId, ChargeType charge, DateOnly month, CancellationToken cancellationToken)
    {
        if (!charge.IsMetered)
        {
            return Error.Conflict("utility_bill.room_is_empty", Text($"Nobody rented this room in {month:MMMM yyyy}, so there is nobody to charge."));
        }

        return (await prices.GetForUnitAsync(unitId, month, cancellationToken)).Value.FirstOrDefault(price => price.ChargeTypeId == charge.Id) is { } price
            ? (price.Amount, price.CurrencyCode)
            : Error.Conflict(
                "utility_bill.no_price", Text($"{charge.Name} has no price on {month:d MMMM yyyy}. Set one that starts on or before that day."));
    }

    /// <summary>Checks the readings and returns where usage is counted from.</summary>
    private static decimal? ReadMeter(Validation check, UtilityBillRequest request, UtilityBill? last, bool isFirstForTenant)
    {
        CheckReading(check, nameof(request.Reading), request.Reading);
        var isGiven = last is null || request.MeterReplaced || (isFirstForTenant && request.PreviousReading > last.Reading);
        var previous = isGiven ? request.PreviousReading : last!.Reading;
        if (isGiven)
        {
            CheckReading(check, nameof(request.PreviousReading), previous);
        }

        // Otherwise some usage would be billed twice, or never.
        check.Check(
            isGiven || request.PreviousReading is null || request.PreviousReading == previous,
            nameof(request.PreviousReading), Text($"The last bill stopped at {last?.Reading:0.###}. Leave this empty unless the meter was replaced."));
        check.Check(
            !(request.Reading < previous),
            nameof(request.Reading), Text($"This is lower than the previous reading, {previous:0.###}. Was the meter replaced?"));
        return previous;
    }

    private static void CheckReading(Validation check, string field, decimal? value)
    {
        check.Check(value is >= 0 and < ReadingLimit, field, "Enter the number on the meter.");
        check.Check(value is null || decimal.Round(value.Value, 3) == value, field, "Use three decimal places or fewer.");
    }
}
