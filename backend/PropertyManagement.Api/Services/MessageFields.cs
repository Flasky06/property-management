using System.Text.RegularExpressions;
using PropertyManagement.Entities;

namespace PropertyManagement.Services;

/// <summary>The fields a template may use, written as {{firstName}}, and how they are filled in.</summary>
public static partial class MessageFields
{
    public const string FirstName = "firstName";
    public const string Name = "name";
    public const string OrganizationName = "organizationName";
    public const string PropertyName = "propertyName";
    public const string UnitName = "unitName";
    public const string LeaseNumber = "leaseNumber";
    public const string StartDate = "startDate";
    public const string DueDay = "dueDay";

    private static readonly string[] ForEveryKind = [FirstName, Name, OrganizationName, PropertyName, UnitName, LeaseNumber];

    public static IReadOnlyList<string> For(MessageKind kind) =>
        kind == MessageKind.Welcome ? [.. ForEveryKind, StartDate, DueDay] : ForEveryKind;

    /// <summary>Records a problem for a field this kind of message does not have, or one with brackets missing.</summary>
    public static void Check(Validation check, string field, string? text, MessageKind kind)
    {
        if (text is null)
        {
            return;
        }

        var unknown = UsedIn(text).Except(For(kind)).ToList();
        check.Check(unknown.Count == 0, field, $"This kind of message has no {Write(unknown)}. You can use {Write(For(kind))}.");
        var rest = Placeholder().Replace(text, "");
        check.Check(
            !rest.Contains("{{", StringComparison.Ordinal) && !rest.Contains("}}", StringComparison.Ordinal),
            field, "Write each field with two brackets on both sides, such as {{firstName}}.");
    }

    public static IEnumerable<string> UsedIn(params string?[] texts) =>
        texts.SelectMany(text => Placeholder().Matches(text ?? "")).Select(match => match.Groups[1].Value).Distinct();

    /// <param name="values">Must have every field the text uses.</param>
    public static string Fill(string text, IReadOnlyDictionary<string, string> values) =>
        Placeholder().Replace(text, match => values[match.Groups[1].Value]);

    private static string Write(IEnumerable<string> fields) => string.Join(", ", fields.Select(field => "{{" + field + "}}"));

    [GeneratedRegex(@"\{\{\s*(\w+)\s*\}\}")]
    private static partial Regex Placeholder();
}
