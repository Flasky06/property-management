using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record PaymentRequest
{
    /// <summary>In the currency of the lease.</summary>
    public decimal? Amount { get; init; }

    /// <summary>The day the tenant paid, today or earlier.</summary>
    public DateOnly? PaidOn { get; init; }

    public Guid PaymentMethodId { get; init; }

    /// <summary>Such as the M-Pesa code. Each payment method says whether it is needed.</summary>
    public string? TransactionCode { get; init; }

    public string? Note { get; init; }

    /// <summary>
    /// Set to true to record a payment without a code although one with the same amount, method and day is already there.
    /// </summary>
    public bool AllowSimilar { get; init; }
}

/// <param name="From">The first day of payment to include.</param>
/// <param name="To">The last day of payment to include.</param>
public sealed record PaymentSearch(
    Guid? PropertyId = null,
    Guid? LeaseId = null,
    Guid? TenantId = null,
    Guid? PaymentMethodId = null,
    string? TransactionCode = null,
    DateOnly? From = null,
    DateOnly? To = null,
    bool IncludeVoided = false);

/// <param name="UsedFor">The invoices it settled, oldest first.</param>
/// <param name="Unused">What waits for the next invoice. Zero once the payment is void.</param>
public sealed record PaymentResponse(
    Guid Id,
    string Number,
    Guid LeaseId,
    string LeaseNumber,
    Guid PropertyId,
    IReadOnlyList<string> Rooms,
    IReadOnlyList<string> Tenants,
    Guid PaymentMethodId,
    string Method,
    string? TransactionCode,
    decimal Amount,
    string CurrencyCode,
    DateOnly PaidOn,
    string? Note,
    DateTimeOffset RecordedAt,
    IReadOnlyList<InvoicePartResponse> UsedFor,
    decimal Unused,
    VoidedResponse? Voided)
{
    public static PaymentResponse From(Payment payment, LeaseAccount account)
    {
        IReadOnlyList<InvoicePartResponse> usedFor =
        [
            .. account.FindUses(payment.Id)
                .GroupBy(found => found.Invoice)
                .Select(found => new InvoicePartResponse(found.Key.Id, found.Key.Reference, found.Key.Month, found.Sum(use => use.Amount))),
        ];
        return new(
            payment.Id,
            payment.Reference,
            payment.LeaseId,
            payment.LeaseReference,
            payment.PropertyId,
            payment.Rooms,
            [.. payment.Tenants.Select(tenant => tenant.Name)],
            payment.PaymentMethodId,
            payment.MethodName,
            payment.TransactionCode,
            payment.Amount,
            payment.CurrencyCode,
            payment.PaidOn,
            payment.Note,
            payment.CreatedAt,
            usedFor,
            payment.Voided is null ? payment.Amount - usedFor.Sum(invoice => invoice.Amount) : 0,
            VoidedResponse.From(payment.Voided));
    }
}

/// <summary>The part of a payment or write-off that went to one invoice.</summary>
public sealed record InvoicePartResponse(Guid InvoiceId, string Number, DateOnly Month, decimal Amount);
