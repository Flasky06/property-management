namespace PropertyManagement.Entities;

/// <summary>A range of whole days. Both ends are included; no end means it continues.</summary>
public readonly record struct DateRange(DateOnly From, DateOnly? To)
{
    private DateOnly LastDay => To ?? DateOnly.MaxValue;

    public bool Contains(DateOnly day) => From <= day && day <= LastDay;

    /// <summary>The day itself, or the end of the range that is closest to it.</summary>
    public DateOnly Nearest(DateOnly day) => day < From ? From : day > LastDay ? LastDay : day;

    public bool Overlaps(DateRange other) => From <= other.LastDay && other.From <= LastDay;
}
