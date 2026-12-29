using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record ListPriceRequest
{
    public Guid ChargeTypeId { get; init; }

    /// <summary>Whether the amount is for the whole unit or each space. If empty, follows how the unit or category is let.</summary>
    public LettingMode? LettingMode { get; init; }

    /// <summary>
    /// What one interval costs or, if the charge follows area or usage, what one square metre or metered unit costs.
    /// Zero means the charge is not made, which lets one unit opt out of its category's price.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>The organization's own currency if empty.</summary>
    public string? CurrencyCode { get; init; }

    /// <summary>
    /// With <see cref="IntervalUnit"/>: 1 Month is monthly, 3 Month is quarterly. Leave both empty for one-off, or for a
    /// charge that follows usage, which is billed whenever the meter is read.
    /// </summary>
    public int? IntervalCount { get; init; }

    public IntervalUnit? IntervalUnit { get; init; }

    public DateOnly? EffectiveFrom { get; init; }
}

/// <param name="EffectiveTo">Set only if the price was ended. A later price also replaces it.</param>
/// <param name="IsInherited">True when a unit takes this price from its category.</param>
public sealed record ListPriceResponse(
    Guid Id,
    Guid ChargeTypeId,
    LettingMode LettingMode,
    decimal Amount,
    string CurrencyCode,
    int? IntervalCount,
    IntervalUnit? IntervalUnit,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    bool IsInherited,
    VoidedResponse? Voided)
{
    public static ListPriceResponse From(ListPrice price, bool isInherited = false) => new(
        price.Id,
        price.ChargeTypeId,
        price.LettingMode,
        price.Amount,
        price.CurrencyCode,
        price.IntervalCount,
        price.IntervalUnit,
        price.EffectiveFrom,
        price.EffectiveTo,
        isInherited,
        VoidedResponse.From(price.Voided));
}
