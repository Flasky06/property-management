namespace PropertyManagement.Models;

/// <summary>Anything that edits a record people may have open at the same time.</summary>
public abstract record EditRequest
{
    /// <summary>
    /// The version of the record that was on the screen. If someone has saved it since then, this edit is refused with the
    /// code record.changed, so that nobody's work is overwritten. Leave it out for a new record.
    /// </summary>
    public int? Version { get; init; }
}
