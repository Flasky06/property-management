using System.Globalization;

namespace PropertyManagement.Services;

internal static class InvariantText
{
    /// <summary>Writes dates and numbers in messages the same way on every computer.</summary>
    public static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
