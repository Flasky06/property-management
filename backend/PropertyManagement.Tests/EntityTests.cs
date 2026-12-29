using System.Data.SqlTypes;
using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Tests;

public sealed class EntityTests
{
    [Fact]
    public void Ids_sort_by_creation_time_the_way_SQL_Server_compares_them()
    {
        var start = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var ids = Enumerable.Range(0, 500).Select(step => EntityId.New(start.AddMilliseconds(step * 7919L))).ToList();

        Assert.Equal(ids, ids.OrderBy(id => new SqlGuid(id)));
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Theory]
    [InlineData("2027-01-10", "2027-01-20", true)] // identical
    [InlineData("2027-01-20", "2027-01-25", true)] // shares only the last day
    [InlineData("2027-01-01", "2027-01-10", true)] // shares only the first day
    [InlineData("2027-01-21", null, false)] // starts the day after
    [InlineData("2027-01-01", "2027-01-09", false)] // ends the day before
    [InlineData("2027-01-01", null, true)] // open-ended
    public void Date_ranges_include_both_ends(string from, string? to, bool overlaps)
    {
        var range = new DateRange(new(2027, 1, 10), new(2027, 1, 20));
        var other = new DateRange(DateOnly.Parse(from), to is null ? null : DateOnly.Parse(to));

        Assert.Equal(overlaps, range.Overlaps(other));
        Assert.Equal(overlaps, other.Overlaps(range));
    }

    [Theory]
    [InlineData(null, null, 1, 25)]
    [InlineData(0, 0, 1, 1)]
    [InlineData(-3, 5000, 1, 100)]
    [InlineData(4, 50, 4, 50)]
    public void Page_requests_are_kept_within_limits(int? number, int? size, int expectedNumber, int expectedSize)
    {
        var page = new PageRequest(number, size);

        Assert.Equal((expectedNumber, expectedSize), (page.Number, page.Size));
    }
}
