namespace PropertyManagement.Entities;

/// <summary>
/// What the platform charges a client. Nothing to do with the rent invoices that clients send their own tenants.
/// </summary>
public sealed class PlatformInvoice : IVoidable
{
    public Guid Id { get; init; } = EntityId.New();

    /// <summary>Given when it is sent, so a draft that is voided leaves no gap in the numbers.</summary>
    public int? Number { get; set; }

    public required int OrganizationId { get; init; }

    /// <summary>A copy, so a sent invoice stays the same if the client changes its name.</summary>
    public required string ClientName { get; set; }

    public PlatformInvoiceStatus Status { get; set; }

    public required string CurrencyCode { get; init; }

    public required int PaymentDays { get; init; }

    public string? Note { get; init; }

    public List<PlatformInvoiceLine> Lines { get; init; } = [];

    public required DateTimeOffset CreatedAt { get; init; }

    public DateOnly? IssuedOn { get; set; }

    public DateOnly? DueOn { get; set; }

    public DateOnly? PaidOn { get; set; }

    public Voided? Voided { get; set; }

    public decimal Total => Lines.Sum(line => line.Amount);

    /// <summary>What the client still has to pay. Use this in balances and reports: a void invoice counts as zero.</summary>
    public decimal AmountDue => Status == PlatformInvoiceStatus.Sent ? Total : 0;
}

public sealed record PlatformInvoiceLine(string Description, decimal Quantity, decimal UnitPrice)
{
    public decimal Amount => Money.Round(Quantity * UnitPrice);
}
