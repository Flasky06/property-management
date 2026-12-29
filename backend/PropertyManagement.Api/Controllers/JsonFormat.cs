using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Formatters;

namespace PropertyManagement.Controllers;

/// <summary>
/// The JSON of the whole API: names in camelCase, dates as 2027-01-31, times in UTC as
/// 2027-01-31T08:30:00.000Z, choices as text, amounts as numbers, and null for what is empty.
/// </summary>
public static class JsonFormat
{
    private const string OldJsonType = "text/json";

    public static void Apply(JsonSerializerOptions options)
    {
        // Choices travel as text ("Tenant"), never as numbers, and numbers never as text ("500").
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        options.Converters.Add(new DateJsonConverter());
        options.Converters.Add(new TimeJsonConverter());
        options.NumberHandling = JsonNumberHandling.Strict;
    }

    /// <summary>Leaves JSON as the only format, under its one standard name.</summary>
    public static void Apply(FormatterCollection<IInputFormatter> readers, FormatterCollection<IOutputFormatter> writers)
    {
        writers.RemoveType<StringOutputFormatter>();
        foreach (var reader in readers.OfType<SystemTextJsonInputFormatter>())
        {
            reader.SupportedMediaTypes.Remove(OldJsonType);
        }

        foreach (var writer in writers.OfType<SystemTextJsonOutputFormatter>())
        {
            writer.SupportedMediaTypes.Remove(OldJsonType);
        }
    }
}
