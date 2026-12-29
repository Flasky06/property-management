using PropertyManagement.Entities;

namespace PropertyManagement.Models;

/// <param name="Month">Any day in the month to invoice: this month, an earlier one or the next.</param>
/// <param name="PropertyId">Leave empty for every property.</param>
public sealed record InvoiceRunRequest(DateOnly? Month, Guid? PropertyId = null);

/// <param name="Month">Any day in the month to invoice: this month, an earlier one or the next.</param>
public sealed record InvoiceRequest(DateOnly? Month);

public sealed record InvoiceSearch(
    Guid? PropertyId = null, Guid? LeaseId = null, Guid? TenantId = null, DateOnly? Month = null, bool IncludeVoided = false);

/// <param name="AlreadyMade">Leases that had an invoice for the month before this run.</param>
/// <param name="NothingToCharge">Leases with nothing due, such as rent paid every three months.</param>
public sealed record InvoiceRunResponse(DateOnly Month, IReadOnlyList<InvoiceSummary> Made, int AlreadyMade, int NothingToCharge);

/// <summary>For lists.</summary>
/// <param name="Tenants">Everyone on the lease. The first one receives the invoice.</param>
/// <param name="Left">Still to pay. Zero once the invoice is void.</param>
public record InvoiceSummary(
    Guid Id,
    string Number,
    InvoiceStatus Status,
    Guid LeaseId,
    string LeaseNumber,
    Guid PropertyId,
    IReadOnlyList<string> Rooms,
    IReadOnlyList<string> Tenants,
    DateOnly Month,
    DateOnly IssuedOn,
    DateOnly DueOn,
    string CurrencyCode,
    decimal Total,
    decimal Paid,
    decimal WrittenOff,
    decimal Left)
{
    public static InvoiceSummary From(Invoice invoice, LeaseAccount account, DateOnly today) => new(
        invoice.Id,
        invoice.Reference,
        account.GetStatus(invoice, today),
        invoice.LeaseId,
        invoice.LeaseReference,
        invoice.PropertyId,
        invoice.Rooms,
        [.. invoice.Tenants.Select(tenant => tenant.Name)],
        invoice.Month,
        invoice.IssuedOn,
        invoice.DueOn,
        invoice.CurrencyCode,
        invoice.Total,
        account.FindCharges(invoice.Id).Sum(charge => charge.Paid),
        account.FindCharges(invoice.Id).Sum(charge => charge.WrittenOff),
        account.FindCharges(invoice.Id).Sum(charge => charge.Left));
}

public sealed record InvoiceResponse : InvoiceSummary
{
    private InvoiceResponse(InvoiceSummary summary)
        : base(summary)
    {
    }

    public required IReadOnlyList<InvoiceLineResponse> Lines { get; init; }

    /// <summary>The payments that settled it, or part of it.</summary>
    public required IReadOnlyList<PaymentUseResponse> Payments { get; init; }

    public required IReadOnlyList<WriteOffUseResponse> WriteOffs { get; init; }

    public required VoidedResponse? Voided { get; init; }

    public static new InvoiceResponse From(Invoice invoice, LeaseAccount account, DateOnly today) => new(InvoiceSummary.From(invoice, account, today))
    {
        Lines = [.. invoice.Lines.Select(InvoiceLineResponse.From)],
        Payments = PaymentUseResponse.From(account.FindCharges(invoice.Id)),
        WriteOffs = WriteOffUseResponse.From(account.FindCharges(invoice.Id)),
        Voided = VoidedResponse.From(invoice.Voided),
    };
}

/// <param name="FirstDay">The first day the line covers. Water used last month shows last month's days.</param>
/// <param name="Used">Set only if the charge follows a meter, like UnitOfMeasure and PricePerUnit.</param>
public sealed record InvoiceLineResponse(
    string Charge, DateOnly FirstDay, DateOnly LastDay, string? Room, decimal? Used, string? UnitOfMeasure, decimal? PricePerUnit, decimal Amount)
{
    public static InvoiceLineResponse From(InvoiceLine line) =>
        new(line.Name, line.From, line.To, line.Room, line.Used, line.UnitOfMeasure, line.PricePerUnit, line.Amount);
}

/// <summary>A payment, or the part of it that settled something.</summary>
public sealed record PaymentUseResponse(Guid PaymentId, string Number, DateOnly PaidOn, string Method, string? TransactionCode, decimal Amount)
{
    public static IReadOnlyList<PaymentUseResponse> From(IEnumerable<AccountCharge> charges) =>
    [
        .. charges
            .SelectMany(charge => charge.Uses)
            .GroupBy(use => use.Payment)
            .Select(uses => new PaymentUseResponse(
                uses.Key.Id, uses.Key.Reference, uses.Key.PaidOn, uses.Key.MethodName, uses.Key.TransactionCode, uses.Sum(use => use.Amount))),
    ];
}
