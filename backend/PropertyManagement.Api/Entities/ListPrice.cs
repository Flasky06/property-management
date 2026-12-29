namespace PropertyManagement.Entities;

/// <summary>
/// The asking price for one charge, used to fill in a draft lease. Never read by a signed lease.
/// It applies from its start date until a later price for the same charge starts, or until EffectiveTo.
/// </summary>
public sealed class ListPrice : OrganizationEntity, IVoidable
{
    /// <summary>Set for a category price. Exactly one of this and UnitId is set.</summary>
    public Guid? UnitCategoryId { get; init; }

    /// <summary>Set when the price is for one unit only.</summary>
    public Guid? UnitId { get; init; }

    public required Guid ChargeTypeId { get; init; }

    /// <summary>Whether the amount is for the whole unit or for each space in it.</summary>
    public required LettingMode LettingMode { get; init; }

    public required decimal Amount { get; init; }

    public required string CurrencyCode { get; init; }

    /// <summary>Every how many weeks, months or years it is charged. Empty for a one-off charge.</summary>
    public int? IntervalCount { get; init; }

    public IntervalUnit? IntervalUnit { get; init; }

    public required DateOnly EffectiveFrom { get; init; }

    public DateOnly? EffectiveTo { get; set; }

    public Voided? Voided { get; set; }
}
