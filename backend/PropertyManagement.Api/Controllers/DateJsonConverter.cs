using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PropertyManagement.Controllers;

/// <summary>Refuses years such as 0227 or 9999. They are typing mistakes, and calculations with them can fail.</summary>
internal sealed class DateJsonConverter : JsonConverter<DateOnly>
{
    public const string Message = "Enter a date between 1900 and 2199, such as 2027-01-31.";

    private const string Format = "yyyy-MM-dd";

    public override DateOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String
        && DateOnly.TryParseExact(reader.GetString(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        && date.Year is >= 1900 and < 2200
            ? date
            : throw new JsonException(Message);

    public override void Write(Utf8JsonWriter writer, DateOnly value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString(Format, CultureInfo.InvariantCulture));
}
