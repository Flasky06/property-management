namespace PropertyManagement.Entities;

public static class PersonName
{
    /// <summary>The whole name for display. The middle name is optional.</summary>
    public static string Join(string first, string? middle, string last) =>
        middle is null ? $"{first} {last}" : $"{first} {middle} {last}";
}
