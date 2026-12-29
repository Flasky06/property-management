using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record PlatformInvoiceRequest
{
    /// <summary>The client to charge.</summary>
    public required int OrganizationId { get; init; }

    /// <summary>KES if empty.</summary>
    public string? CurrencyCode { get; init; }

    /// <summary>How many days after sending it the client has to pay.</summary>
    public int PaymentDays { get; init; } = 14;

    public IReadOnlyList<PlatformInvoiceLineRequest> Lines { get; init; } = [];

    /// <summary>Shown to the client, for example how to pay.</summary>
    public string? Note { get; init; }
}

public sealed record PlatformInvoiceLineRequest
{
    public string? Description { get; init; }

    public decimal Quantity { get; init; } = 1;

    public decimal? UnitPrice { get; init; }
}

public sealed record PlatformInvoicePaidRequest
{
    public required DateOnly PaidOn { get; init; }
}

public sealed record PlatformInvoiceSearch(int? OrganizationId = null, PlatformInvoiceStatus? Status = null);

/// <param name="Number">Empty until the invoice is sent.</param>
/// <param name="AmountDue">Zero unless it was sent and is neither paid nor void.</param>
public sealed record PlatformInvoiceResponse(
    Guid Id,
    string? Number,
    int OrganizationId,
    string ClientName,
    PlatformInvoiceStatus Status,
    string CurrencyCode,
    IReadOnlyList<PlatformInvoiceLineResponse> Lines,
    decimal Total,
    decimal AmountDue,
    int PaymentDays,
    string? Note,
    DateTimeOffset CreatedAt,
    DateOnly? IssuedOn,
    DateOnly? DueOn,
    DateOnly? PaidOn,
    VoidedResponse? Voided)
{
    public static PlatformInvoiceResponse From(PlatformInvoice invoice) => new(
        invoice.Id,
        FormatNumber(invoice.Number),
        invoice.OrganizationId,
        invoice.ClientName,
        invoice.Status,
        invoice.CurrencyCode,
        [.. invoice.Lines.Select(line => new PlatformInvoiceLineResponse(line.Description, line.Quantity, line.UnitPrice, line.Amount))],
        invoice.Total,
        invoice.AmountDue,
        invoice.PaymentDays,
        invoice.Note,
        invoice.CreatedAt,
        invoice.IssuedOn,
        invoice.DueOn,
        invoice.PaidOn,
        VoidedResponse.From(invoice.Voided));

    public static string? FormatNumber(int? number) => number is null ? null : $"INV-{number:D5}";
}

public sealed record PlatformInvoiceLineResponse(string Description, decimal Quantity, decimal UnitPrice, decimal Amount);
