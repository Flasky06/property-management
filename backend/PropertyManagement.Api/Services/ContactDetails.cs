using System.Text.RegularExpressions;

namespace PropertyManagement.Services;

/// <summary>One set of rules for the emails and mobile numbers of users, tenants and everyone else.</summary>
internal static partial class ContactDetails
{
    public static string? ReadEmail(Validation check, string field, string? value, bool isRequired)
    {
        var email = isRequired ? check.Required(field, value, 254) : check.Optional(field, value, 254);
        check.Check(string.IsNullOrEmpty(email) || EmailPattern().IsMatch(email), field, "Enter a valid email address.");
        return email;
    }

    public static string? ReadMobile(Validation check, string field, string? value, bool isRequired)
    {
        var text = isRequired ? check.Required(field, value, 30) : check.Optional(field, value, 30);
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var mobile = FormatMobile(text);
        check.Check(mobile is not null, field, "Enter a mobile number such as 0712 345 678. For another country, start with + and its code.");
        return mobile;
    }

    /// <summary>
    /// Returns the number as +254712345678, ready for SMS, or null if it is not one. Numbers without a
    /// country code are Kenyan. Numbers with another country's code keep it.
    /// </summary>
    public static string? FormatMobile(string value)
    {
        var number = Separators().Replace(value, "");
        if (KenyanMobile().Match(number) is { Success: true } kenyan)
        {
            return "+254" + kenyan.Groups[1].Value;
        }

        return ForeignNumber().IsMatch(number) ? number : null;
    }

    /// <summary>Lets a search for "0712 345" find a number saved as +254712345678.</summary>
    public static string? ToSearchText(string? text)
    {
        var number = Separators().Replace(text ?? "", "");
        return PartOfNumber().Match(number) is { Success: true } part ? part.Groups[1].Value : text;
    }

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+\z")]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"[\s\-().]")]
    private static partial Regex Separators();

    [GeneratedRegex(@"^(?:\+?254)?0?([17][0-9]{8})\z")]
    private static partial Regex KenyanMobile();

    [GeneratedRegex(@"^\+(?!254)[1-9][0-9]{6,14}\z")]
    private static partial Regex ForeignNumber();

    [GeneratedRegex(@"^0?(\+?[0-9]+)\z")]
    private static partial Regex PartOfNumber();
}
