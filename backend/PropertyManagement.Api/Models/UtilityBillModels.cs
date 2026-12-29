using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record UtilityBillRequest
{
    /// <summary>
    /// Set amounts in the lease, such as garbage collection, go on the invoice without a bill. Enter one only to charge a
    /// month that was missed.
    /// </summary>
    public Guid ChargeTypeId { get; init; }

    /// <summary>Any day in the month the bill is for.</summary>
    public DateOnly? Month { get; init; }

    /// <summary>Needed only if more than one tenant had the room that month.</summary>
    public Guid? LeaseId { get; init; }

    /// <summary>The number on the meter now. Leave empty for a set amount, such as garbage collection or parking.</summary>
    public decimal? Reading { get; init; }

    /// <summary>
    /// Needed for a room's first bill, or with MeterReplaced. Otherwise the last bill's reading is used. A tenant's first
    /// bill can start from the reading when they moved in, so they do not pay for usage before that.
    /// </summary>
    public decimal? PreviousReading { get; init; }

    /// <summary>The meter was changed since the last bill. PreviousReading is then what the new one started at.</summary>
    public bool MeterReplaced { get; init; }
}

public sealed record UtilityBillSearch(
    Guid? PropertyId = null, Guid? UnitId = null, Guid? LeaseId = null, Guid? ChargeTypeId = null, DateOnly? Month = null, bool IncludeVoided = false);

/// <param name="LeaseId">Whose bill it is. Empty if the room was empty, or if its beds share the meter.</param>
/// <param name="Used">Empty for a set amount, like PricePerUnit.</param>
/// <param name="AmountDue">The total, or zero once the bill is void.</param>
public sealed record UtilityBillResponse(
    Guid Id,
    Guid ChargeTypeId,
    string Charge,
    Guid PropertyId,
    Guid UnitId,
    string Unit,
    Guid? LeaseId,
    DateOnly Month,
    decimal? PreviousReading,
    decimal? Reading,
    decimal? Used,
    string? UnitOfMeasure,
    decimal? PricePerUnit,
    decimal Total,
    decimal AmountDue,
    string CurrencyCode,
    VoidedResponse? Voided)
{
    public static UtilityBillResponse From(UtilityBill bill) => new(
        bill.Id,
        bill.ChargeTypeId,
        bill.ChargeName,
        bill.PropertyId,
        bill.UnitId,
        bill.UnitNumber,
        bill.LeaseId,
        bill.Month,
        bill.PreviousReading,
        bill.Reading,
        bill.Used,
        bill.UnitOfMeasure,
        bill.IsMetered ? bill.Price : null,
        bill.Total,
        bill.AmountDue,
        bill.CurrencyCode,
        VoidedResponse.From(bill.Voided));
}
