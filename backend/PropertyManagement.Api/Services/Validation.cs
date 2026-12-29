using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Services;

/// <summary>Collects every problem with a request, so the caller can fix them in one go.</summary>
public sealed class Validation
{
    private readonly Dictionary<string, List<string>> _messages = [];

    public bool Failed => _messages.Count > 0;

    public void Add(string field, string message)
    {
        if (!_messages.TryGetValue(field, out var messages))
        {
            _messages[field] = messages = [];
        }

        messages.Add(message);
    }

    public void Check(bool isValid, string field, string message)
    {
        if (!isValid)
        {
            Add(field, message);
        }
    }

    /// <summary>Returns the trimmed text, or records a problem if there is none or too much.</summary>
    public string Required(string field, string? value, int maxLength)
    {
        var text = Optional(field, value, maxLength);
        Check(text is not null, field, "Enter a value.");
        return text ?? "";
    }

    /// <summary>For dates and numbers.</summary>
    public void Required<T>(string field, T? value)
        where T : struct => Check(value is not null, field, "Enter a value.");

    /// <summary>Returns the amount, or records a problem unless it is above zero and in whole cents.</summary>
    public decimal Amount(string field, decimal? amount)
    {
        Check(amount is > 0 and < Money.Limit, field, "Enter an amount above zero.");
        Check(amount is null || Money.Round(amount.Value) == amount, field, "Use two decimal places or fewer.");
        return amount.GetValueOrDefault();
    }

    /// <summary>Returns the trimmed text, or null if it is blank.</summary>
    public string? Optional(string field, string? value, int maxLength)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        Check(text.Length <= maxLength, field, $"Use {maxLength} characters or fewer.");
        return text;
    }

    /// <summary>Reads a person's names. Only the middle name may be left out.</summary>
    /// <param name="prefix">Goes before each field name in messages.</param>
    public (string First, string? Middle, string Last) PersonName(string prefix, string? first, string? middle, string? last) => (
        Required(prefix + "FirstName", first, 100),
        Optional(prefix + "MiddleName", middle, 100),
        Required(prefix + "LastName", last, 100));

    /// <summary>Returns the choice, or records a problem if there is none or it is not a listed one.</summary>
    public TEnum RequiredChoice<TEnum>(string field, TEnum? value)
        where TEnum : struct, Enum =>
        Choice(field, value, isRequired: true).GetValueOrDefault();

    public TEnum? Choice<TEnum>(string field, TEnum? value, bool isRequired)
        where TEnum : struct, Enum
    {
        Check(value is null ? !isRequired : Enum.IsDefined(value.Value), field, "Choose one of the listed values.");
        return value;
    }

    public Error ToError() => ToError(_messages.ToDictionary(entry => entry.Key, entry => entry.Value.ToArray()));

    public static Error ToError(IReadOnlyDictionary<string, string[]> fields) =>
        new(ErrorKind.Validation, "validation_failed", "Some of the information is missing or not valid.", fields);
}
