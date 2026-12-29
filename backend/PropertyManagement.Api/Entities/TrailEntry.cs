namespace PropertyManagement.Entities;

/// <summary>One thing someone did. Entries are only ever added.</summary>
/// <param name="OrganizationId">Whose trail it is in. Empty for the platform's own.</param>
/// <param name="UserId">Who did it. Empty if nobody was signed in.</param>
/// <param name="RecordId">For a membership, the ID of the user it gives access to.</param>
/// <param name="Changes">For a new record, every field that was filled in.</param>
public sealed record TrailEntry(
    Guid Id,
    DateTimeOffset At,
    int? OrganizationId,
    Guid? UserId,
    TrailAction Action,
    string RecordType,
    string RecordId,
    string? RecordName,
    IReadOnlyList<TrailChange> Changes);

public sealed record TrailChange(string Field, string? Before, string? After);

/// <summary>The trail shows that this changed, but not its value.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class HiddenInTrailAttribute(string? shownAs = null) : Attribute
{
    public string? ShownAs { get; } = shownAs;
}

/// <summary>Left out of the trail, because it is housekeeping or repeats another field.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class)]
public sealed class NotInTrailAttribute : Attribute;
