using PropertyManagement.Entities;

namespace PropertyManagement.Models;

/// <summary>Where a lease stands today.</summary>
/// <param name="Owed">Everything still to pay, including what is not due yet.</param>
/// <param name="Arrears">The part of it whose due day has passed.</param>
/// <param name="Overpaid">Money that waits for the next invoice.</param>
/// <param name="Months">Newest first.</param>
public sealed record RentAccountResponse(
    Guid LeaseId,
    string LeaseNumber,
    LeaseStatus LeaseStatus,
    IReadOnlyList<string> Rooms,
    IReadOnlyList<string> Tenants,
    string CurrencyCode,
    decimal Charged,
    decimal Paid,
    decimal WrittenOff,
    decimal Owed,
    decimal Arrears,
    decimal Overpaid,
    IReadOnlyList<RentMonth> Months);

/// <summary>
/// One lease in one month, or an empty room. Charges belong to the month they cover: water used in January is under
/// January, although the invoice came in February. Rent for several months is under the first of them.
/// </summary>
/// <param name="FirstDay">The first day the tenants had the room that month.</param>
/// <param name="Paid">What was paid of this month's charges, whenever it was paid.</param>
/// <param name="WrittenOff">What the landlord decided not to collect of this month's charges.</param>
/// <param name="Arrears">What is still not paid of this month's charges, once it is overdue.</param>
/// <param name="Overpaid">How much the tenant was ahead at the end of the month.</param>
/// <param name="Balance">What the tenant owed at the end of the month. Below zero if they were ahead.</param>
/// <param name="Payments">The payments that settled this month's charges.</param>
public sealed record RentMonth(
    DateOnly Month,
    bool IsVacant,
    Guid? LeaseId,
    string? LeaseNumber,
    IReadOnlyList<string> Rooms,
    IReadOnlyList<string> Tenants,
    DateOnly? FirstDay,
    DateOnly? LastDay,
    string? CurrencyCode,
    decimal Charged,
    decimal Paid,
    decimal WrittenOff,
    decimal Arrears,
    decimal Overpaid,
    decimal Balance,
    IReadOnlyList<RentMonthCharge> Charges,
    IReadOnlyList<PaymentUseResponse> Payments)
{
    public static RentMonth Vacant(DateOnly month, string room) => new(
        month,
        IsVacant: true,
        LeaseId: null,
        LeaseNumber: null,
        Rooms: [room],
        Tenants: [],
        FirstDay: null,
        LastDay: null,
        CurrencyCode: null,
        Charged: 0,
        Paid: 0,
        WrittenOff: 0,
        Arrears: 0,
        Overpaid: 0,
        Balance: 0,
        Charges: [],
        Payments: []);

    public static RentMonth From(Lease lease, LeaseAccount account, DateOnly month, DateOnly today)
    {
        var days = lease.GetDays();
        var (from, to) = (days.Nearest(month), days.Nearest(Months.EndOf(month)));
        var charges = account.Charges.Where(charge => charge.Month == month).ToList();
        var balance = account.GetBalance(month);
        return new(
            month,
            IsVacant: false,
            lease.Id,
            lease.Reference,
            [.. lease.Units.Select(unit => unit.Name)],
            [.. lease.GetTermsOn(from).Tenants.Select(tenant => tenant.Name)],
            from,
            to,
            lease.CurrencyCode,
            charges.Sum(charge => charge.Line.Amount),
            charges.Sum(charge => charge.Paid),
            charges.Sum(charge => charge.WrittenOff),
            account.FindOverdue(today).Where(charge => charge.Month == month).Sum(charge => charge.Left),
            Math.Max(-balance, 0),
            balance,
            [.. charges.Select(charge => new RentMonthCharge(charge.Line.Name, charge.Line.Amount, charge.Left))],
            PaymentUseResponse.From(charges));
    }
}

public sealed record RentMonthCharge(string Charge, decimal Amount, decimal Left);

/// <param name="Totals">For every lease in arrears, not only this page. One for each currency.</param>
/// <param name="Leases">Those that have waited longest first.</param>
public sealed record ArrearsResponse(DateOnly OnDay, IReadOnlyList<ArrearsTotal> Totals, Page<LeaseArrears> Leases);

public sealed record ArrearsTotal(string CurrencyCode, decimal Arrears, int Leases);

/// <param name="LeaseStatus">Ended means the tenant has left and still owes.</param>
/// <param name="Owed">Arrears and everything that is not due yet.</param>
/// <param name="OldestDueOn">The due day of the oldest invoice that is not fully paid.</param>
/// <param name="Invoices">The numbers of the overdue invoices, oldest first.</param>
public sealed record LeaseArrears(
    Guid LeaseId,
    string LeaseNumber,
    LeaseStatus LeaseStatus,
    Guid PropertyId,
    IReadOnlyList<string> Rooms,
    IReadOnlyList<string> Tenants,
    string CurrencyCode,
    decimal Arrears,
    decimal Owed,
    DateOnly OldestDueOn,
    int DaysOverdue,
    IReadOnlyList<string> Invoices)
{
    /// <summary>Null if nothing is overdue.</summary>
    public static LeaseArrears? From(Lease lease, LeaseAccount account, DateOnly today)
    {
        var overdue = account.FindOverdue(today).ToList();
        if (overdue.Count == 0)
        {
            return null;
        }

        var (oldest, latest) = (overdue[0].Invoice, overdue[^1].Invoice);
        return new(
            latest.LeaseId,
            latest.LeaseReference,
            lease.GetStatus(today),
            latest.PropertyId,
            latest.Rooms,
            [.. latest.Tenants.Select(tenant => tenant.Name)],
            latest.CurrencyCode,
            overdue.Sum(charge => charge.Left),
            account.Owed,
            oldest.DueOn,
            today.DayNumber - oldest.DueOn.DayNumber,
            [.. overdue.Select(charge => charge.Invoice.Reference).Distinct()]);
    }
}
