using System.Globalization;

namespace PropertyManagement.Models;

/// <param name="Code">Two letters, such as KE.</param>
public sealed record Country(string Code, string Name);

public static class Countries
{
    public static readonly IReadOnlyList<Country> All =
        [.. CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(culture => new RegionInfo(culture.Name))
            .Where(region => region.TwoLetterISORegionName is [>= 'A' and <= 'Z', >= 'A' and <= 'Z'])
            .DistinctBy(region => region.TwoLetterISORegionName)
            .Select(region => new Country(region.TwoLetterISORegionName, region.EnglishName))
            .OrderBy(country => country.Name, StringComparer.InvariantCulture)];

    private static readonly HashSet<string> Codes = [.. All.Select(country => country.Code)];

    public static bool Exists(string code) => Codes.Contains(code);
}
