using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record WriteOffRequest
{
    /// <summary>In the currency of the lease. Some or all of what is owed, and never more.</summary>
    public decimal? Amount { get; init; }

    /// <summary>Leave empty to start with the oldest unpaid invoice.</summary>
    public Guid? InvoiceId { get; init; }

    public string? Reason { get; init; }

    /// <summary>Set to true to record a write-off although one of the same amount was already made for the lease today.</summary>
    public bool AllowSimilar { get; init; }
}

/// <param name="From">The first day of write-offs to include.</param>
/// <param name="To">The last day of write-offs to include.</param>
public sealed record WriteOffSearch(
    Guid? PropertyId = null, Guid? LeaseId = null, Guid? TenantId = null, DateOnly? From = null, DateOnly? To = null, bool IncludeVoided = false);

public sealed record WriteOffResponse(
    Guid Id,
    string Number,
    Guid LeaseId,
    string LeaseNumber,
    Guid PropertyId,
    IReadOnlyList<string> Rooms,
    IReadOnlyList<string> Tenants,
    decimal Amount,
    string CurrencyCode,
    DateOnly WrittenOffOn,
    string Reason,
    IReadOnlyList<InvoicePartResponse> Invoices,
    VoidedResponse? Voided)
{
    public static WriteOffResponse From(WriteOff writeOff) => new(
        writeOff.Id,
        writeOff.Reference,
        writeOff.LeaseId,
        writeOff.LeaseReference,
        writeOff.PropertyId,
        writeOff.Rooms,
        [.. writeOff.Tenants.Select(tenant => tenant.Name)],
        writeOff.Amount,
        writeOff.CurrencyCode,
        writeOff.WrittenOffOn,
        writeOff.Reason,
        [.. writeOff.Invoices.Select(part => new InvoicePartResponse(part.InvoiceId, part.Reference, part.Month, part.Amount))],
        VoidedResponse.From(writeOff.Voided));
}

/// <summary>A write-off, or the part of it that is about one invoice.</summary>
public sealed record WriteOffUseResponse(Guid WriteOffId, string Number, DateOnly WrittenOffOn, string Reason, decimal Amount)
{
    public static IReadOnlyList<WriteOffUseResponse> From(IEnumerable<AccountCharge> charges) =>
    [
        .. charges
            .SelectMany(charge => charge.WriteOffs)
            .GroupBy(use => use.WriteOff)
            .Select(uses => new WriteOffUseResponse(uses.Key.Id, uses.Key.Reference, uses.Key.WrittenOffOn, uses.Key.Reason, uses.Sum(use => use.Amount))),
    ];
}
