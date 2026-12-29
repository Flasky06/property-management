namespace PropertyManagement.Entities;

/// <summary>Records are never deleted. A voided one no longer counts, but stays with who voided it, when and why.</summary>
public sealed record Voided(Guid ByUserId, DateTimeOffset At, string Reason);

public interface IVoidable
{
    Voided? Voided { get; set; }
}
