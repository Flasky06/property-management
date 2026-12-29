using System.Diagnostics;

namespace PropertyManagement.Controllers;

/// <summary>
/// Gives each request an ID that is in its answer and on every line it writes to the log, so that one can be found from the
/// other. The web app can send its own.
/// </summary>
public static class CorrelationId
{
    public const string Header = "X-Correlation-ID";

    private const int MaxLength = 64;

    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var sent = context.Request.Headers[Header].ToString();
        var id = IsSafe(sent) ? sent : Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
        context.TraceIdentifier = id;

        // Set late, because an unexpected error clears the headers.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[Header] = id;
            return Task.CompletedTask;
        });

        var log = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(CorrelationId));
        using (log.BeginScope(new Dictionary<string, object> { [nameof(CorrelationId)] = id }))
        {
            await next(context);
        }
    });

    /// <summary>Anything else could put false lines into the log.</summary>
    private static bool IsSafe(string id) =>
        id.Length is > 0 and <= MaxLength && id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');
}
