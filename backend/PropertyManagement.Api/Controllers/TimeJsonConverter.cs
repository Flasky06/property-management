using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PropertyManagement.Controllers;

/// <summary>Writes every time in UTC in the form that JavaScript uses too, such as 2026-12-29T08:30:00.000Z.</summary>
internal sealed class TimeJsonConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDateTimeOffset();

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
}
