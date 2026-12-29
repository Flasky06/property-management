namespace PropertyManagement.Entities;

/// <summary>
/// One line: a charge, for a room, for a month. The price and names are copied, so later changes never alter it. It goes
/// on the tenant's next invoice.
/// </summary>
public sealed class UtilityBill : OrganizationEntity, IVoidable
{
    public required Guid PropertyId { get; init; }

    public required Guid UnitId { get; init; }

    public required string UnitNumber { get; init; }

    /// <summary>Whose bill it is. Empty if the room was empty, or if its beds share the meter.</summary>
    public Guid? LeaseId { get; init; }

    public required Guid ChargeTypeId { get; init; }

    public required string ChargeName { get; init; }

    /// <summary>The first day of the month it is for.</summary>
    public required DateOnly Month { get; init; }

    /// <summary>What the meter showed before and after. Both are empty for a set amount, such as garbage collection.</summary>
    public decimal? PreviousReading { get; init; }

    public decimal? Reading { get; init; }

    public string? UnitOfMeasure { get; init; }

    /// <summary>For each unit used, or the whole amount if there is no meter.</summary>
    public required decimal Price { get; init; }

    public required string CurrencyCode { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public Voided? Voided { get; set; }

    public bool IsMetered => Reading is not null;

    public decimal? Used => Reading - PreviousReading;

    public decimal Total => Money.Round((Used ?? 1) * Price);

    /// <summary>Use this in balances and reports: a void bill counts as zero.</summary>
    public decimal AmountDue => Voided is null ? Total : 0;
}
