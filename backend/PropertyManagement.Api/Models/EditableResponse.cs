using System.Text.Json.Serialization;

namespace PropertyManagement.Models;

/// <summary>A record that can be edited.</summary>
public abstract record EditableResponse
{
    /// <summary>Send it back with an edit, so that the edit is refused if someone else has saved the record since.</summary>
    [JsonRequired]
    public int Version { get; init; }

    /// <summary>Two answers are equal if they say the same about a record. How often it was saved is not part of that.</summary>
    public virtual bool Equals(EditableResponse? other) => EqualityContract == other?.EqualityContract;

    public override int GetHashCode() => EqualityContract.GetHashCode();
}
