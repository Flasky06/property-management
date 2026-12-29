namespace PropertyManagement.Entities;

/// <summary>Money received for a lease. Which invoices it paid is worked out by <see cref="LeaseAccount"/>.</summary>
public sealed class Payment : OrganizationEntity, INumbered, IVoidable
{
    /// <summary>Given when it is saved.</summary>
    public int? Number { get; set; }

    public required Guid LeaseId { get; init; }

    public required string LeaseReference { get; init; }

    public required Guid PropertyId { get; init; }

    public List<string> Rooms { get; init; } = [];

    public List<LeaseTenant> Tenants { get; init; } = [];

    public required Guid PaymentMethodId { get; init; }

    /// <summary>A copy, so renaming the method does not change old payments.</summary>
    public required string MethodName { get; init; }

    /// <summary>Such as the M-Pesa code or cheque number.</summary>
    public string? TransactionCode { get; init; }

    public required decimal Amount { get; init; }

    public required string CurrencyCode { get; init; }

    /// <summary>The day the tenant paid, which may be before it was recorded.</summary>
    public required DateOnly PaidOn { get; init; }

    public string? Note { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public Voided? Voided { get; set; }

    public string Reference => $"PAY-{Number:00000}";
}
