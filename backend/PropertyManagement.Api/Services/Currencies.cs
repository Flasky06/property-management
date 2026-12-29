using System.Collections.Frozen;
using System.Globalization;

namespace PropertyManagement.Services;

internal static class Currencies
{
    /// <summary>What a new organization starts with.</summary>
    public const string Default = "KES";

    private static readonly FrozenSet<string> InUse = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
        .Select(culture => new RegionInfo(culture.Name).ISOCurrencySymbol)
        .ToFrozenSet();

    /// <summary>Returns the currency code in capitals, or the default if none was given.</summary>
    public static string Read(Validation check, string field, string? value, string whenEmpty)
    {
        var code = check.Optional(field, value, 3)?.ToUpperInvariant() ?? whenEmpty;
        check.Check(InUse.Contains(code), field, "Use a three-letter currency code, such as KES or USD.");
        return code;
    }
}
