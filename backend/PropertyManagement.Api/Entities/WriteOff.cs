namespace PropertyManagement.Entities;

/// <summary>
/// What a landlord decided not to collect. It is not money: it only lowers what is owed on the invoices it names, so it
/// can never become an overpayment.
/// </summary>
public sealed class WriteOff : OrganizationEntity, INumbered, IVoidable
{
    /// <summary>Given when it is saved.</summary>
    public int? Number { get; set; }

    public required Guid LeaseId { get; init; }

    public required string LeaseReference { get; init; }

    public required Guid PropertyId { get; init; }

    public List<string> Rooms { get; init; } = [];

    public List<LeaseTenant> Tenants { get; init; } = [];

    public List<InvoiceWriteOff> Invoices { get; init; } = [];

    public required string CurrencyCode { get; init; }

    public required DateOnly WrittenOffOn { get; init; }

    public required string Reason { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public Voided? Voided { get; set; }

    public string Reference => $"WOF-{Number:00000}";

    public decimal Amount => Invoices.Sum(invoice => invoice.Amount);
}

/// <summary>The part of a write-off that is about one invoice.</summary>
public sealed record InvoiceWriteOff(Guid InvoiceId, string Reference, DateOnly Month, decimal Amount);
