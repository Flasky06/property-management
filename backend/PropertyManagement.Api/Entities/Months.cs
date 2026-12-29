namespace PropertyManagement.Entities;

/// <summary>A month is written as its first day.</summary>
public static class Months
{
    public static DateOnly StartOf(DateOnly day) => new(day.Year, day.Month, 1);

    public static DateOnly EndOf(DateOnly day) => new(day.Year, day.Month, DateTime.DaysInMonth(day.Year, day.Month));
}
