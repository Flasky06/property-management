using PropertyManagement.Entities;

namespace PropertyManagement.Models;

/// <param name="UserId">Who did it.</param>
/// <param name="RecordId">What it was done to.</param>
public sealed record TrailSearch(
    Guid? UserId = null, TrailAction? Action = null, string? RecordId = null, DateTimeOffset? From = null, DateTimeOffset? To = null);

/// <param name="UserName">Who did it. Empty if nobody was signed in, as with a wrong password.</param>
/// <param name="Changes">Old and new values. Passwords, identity and tax numbers and dates of birth show only as "(hidden)".</param>
public sealed record TrailEntryResponse(
    Guid Id,
    DateTimeOffset At,
    Guid? UserId,
    string? UserName,
    TrailAction Action,
    string RecordType,
    string RecordId,
    string? RecordName,
    IReadOnlyList<TrailChangeResponse> Changes);

public sealed record TrailChangeResponse(string Field, string? Before, string? After);
