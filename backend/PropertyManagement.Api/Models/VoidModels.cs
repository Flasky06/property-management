using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record VoidRequest
{
    /// <summary>Why. It stays on the record.</summary>
    public string? Reason { get; init; }
}

public sealed record VoidedResponse(Guid ByUserId, DateTimeOffset At, string Reason)
{
    public static VoidedResponse? From(Voided? voided) => voided is null ? null : new(voided.ByUserId, voided.At, voided.Reason);
}
