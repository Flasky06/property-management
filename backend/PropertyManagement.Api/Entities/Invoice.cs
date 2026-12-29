namespace PropertyManagement.Entities;

/// <summary>
/// What a tenant has to pay in one month. Everything on it is a copy, so later changes to the lease, prices or names
/// never alter it. A lease has at most one for each month.
/// </summary>
public sealed class Invoice : OrganizationEntity, INumbered, IVoidable
{
    /// <summary>Given when it is saved.</summary>
    public int? Number { get; set; }

    public required Guid LeaseId { get; init; }

    public required string LeaseReference { get; init; }

    public required Guid PropertyId { get; init; }

    public List<string> Rooms { get; init; } = [];

    /// <summary>Everyone on the lease. The first one receives it.</summary>
    public List<LeaseTenant> Tenants { get; init; } = [];

    /// <summary>The first day of the month it is for.</summary>
    public required DateOnly Month { get; init; }

    public required DateOnly IssuedOn { get; init; }

    public required DateOnly DueOn { get; init; }

    public required string CurrencyCode { get; init; }

    public List<InvoiceLine> Lines { get; init; } = [];

    public required DateTimeOffset CreatedAt { get; init; }

    public Voided? Voided { get; set; }

    public string Reference => $"INV-{Number:00000}";

    public decimal Total => Lines.Sum(line => line.Amount);
}

/// <param name="From">The first day it covers, which may be in an earlier month than the invoice.</param>
public sealed record InvoiceLine(Guid ChargeTypeId, string Name, DateOnly From, DateOnly To, decimal Amount)
{
    /// <summary>Set if the line comes from a utility bill, like Room.</summary>
    public Guid? UtilityBillId { get; init; }

    public string? Room { get; init; }

    /// <summary>Set if the charge follows a meter, like everything below it.</summary>
    public decimal? Used { get; init; }

    public string? UnitOfMeasure { get; init; }

    public decimal? PricePerUnit { get; init; }

    public bool IsFor(Guid chargeTypeId, DateOnly month) => ChargeTypeId == chargeTypeId && Months.StartOf(From) == month;
}
