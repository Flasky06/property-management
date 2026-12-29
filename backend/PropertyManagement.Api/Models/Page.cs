using System.Text.Json.Serialization;

namespace PropertyManagement.Models;

/// <param name="Number">The page asked for, from 1. Named as it is in the address.</param>
/// <param name="Size">The most items a page can have.</param>
/// <param name="TotalCount">How many there are on every page together.</param>
public sealed record Page<T>(
    IReadOnlyList<T> Items, [property: JsonPropertyName("page")] int Number, [property: JsonPropertyName("pageSize")] int Size, int TotalCount)
{
    /// <summary>Zero if nothing was found.</summary>
    public int TotalPages => (TotalCount + Size - 1) / Size;

    public Page<TOther> Map<TOther>(Func<T, TOther> convert) => new([.. Items.Select(convert)], Number, Size, TotalCount);
}

public static class Paging
{
    /// <param name="totalCount">How many there are on every page together.</param>
    public static Page<T> TakePage<T>(this IEnumerable<T> ordered, PageRequest page, int totalCount) =>
        new([.. ordered.Skip((page.Number - 1) * page.Size).Take(page.Size)], page.Number, page.Size, totalCount);
}

/// <summary>Which page of a list to return. Out-of-range values are moved to the nearest allowed one.</summary>
public readonly record struct PageRequest
{
    public const int DefaultSize = 25;
    public const int MaxSize = 100;

    public PageRequest(int? number, int? size)
    {
        Number = Math.Max(number ?? 1, 1);
        Size = Math.Clamp(size ?? DefaultSize, 1, MaxSize);
    }

    public int Number { get; }

    public int Size { get; }
}
