using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

/// <summary>
/// Makes every failure answer in the same way: a code for programs, a message for people, and nothing about how the API
/// works inside. Failures that a service reports go through <see cref="ApiController"/>. This covers the rest.
/// </summary>
public static class ErrorResponses
{
    /// <summary>How the framework starts the path of a field in the body.</summary>
    private const string JsonRoot = "$";

    /// <summary>What each status means, and what to say when no service has said something more exact.</summary>
    private static readonly Dictionary<int, (string Code, string Title, string Detail)> Messages = new()
    {
        [StatusCodes.Status400BadRequest] = ("bad_request", "The request is not valid.", "The request could not be read. Check that it is complete."),
        [StatusCodes.Status401Unauthorized] = ("not_signed_in", "Not signed in.", "Sign in first. If you were signed in, your session has ended."),
        [StatusCodes.Status403Forbidden] = ("not_allowed", "Not allowed.", "You do not have permission to do this."),
        [StatusCodes.Status404NotFound] = ("not_found", "Not found.", "This address does not exist."),
        [StatusCodes.Status405MethodNotAllowed] = ("method_not_allowed", "Method not allowed.", "This address cannot be used in this way."),
        [StatusCodes.Status409Conflict] = (Versions.Changed.Code, "This does not fit the current information.", Versions.Changed.Message),
        [StatusCodes.Status413PayloadTooLarge] = ("too_large", "Too large.", "This is too large to send."),
        [StatusCodes.Status415UnsupportedMediaType] = ("unsupported_format", "Unsupported format.", "This is not in a format the API can read."),
        [StatusCodes.Status422UnprocessableEntity] = ("not_possible", "The request cannot be carried out.", "The request could be read, but it makes no sense as it is."),
        [StatusCodes.Status429TooManyRequests] = ("too_many_requests", "Too many requests.", "Too many attempts. Wait a minute and try again."),
        [StatusCodes.Status500InternalServerError] =
            ("unexpected_error", "Something went wrong on our side.", "Try again. If it keeps happening, contact support and give them the reference."),
        [StatusCodes.Status503ServiceUnavailable] = ("busy", "Busy.", "Other changes are taking longer than usual to save. Nothing was changed. Try again in a moment."),
    };

    public static IServiceCollection AddErrorResponses(this IServiceCollection services) => services
        .AddExceptionHandler<UnexpectedErrorHandler>()
        .AddProblemDetails(options => options.CustomizeProblemDetails = context => Describe(context.HttpContext, context.ProblemDetails))
        .PostConfigure<ApiBehaviorOptions>(options => options.InvalidModelStateResponseFactory = RespondUnreadable)
        .Configure<JsonOptions>(options =>
        {
            // Keeps the exception itself, so that it can be told what kind of mistake it was.
            options.AllowInputFormatterExceptionMessages = false;
        });

    public static ObjectResult ToResponse(HttpContext context, Error error, int status)
    {
        var response = new ErrorResponse
        {
            Type = ToType(error.Code),
            Title = Messages[status].Title,
            Status = status,
            Detail = error.Message,
            Instance = context.Request.Path,
            Code = error.Code,
            Errors = error.Fields?.ToDictionary(field => ToFieldName(field.Key), field => field.Value),
        };
        return new ObjectResult(response) { StatusCode = status };
    }

    /// <summary>
    /// Replaces the framework's own wording, and its links to pages about HTTP. The trace ID goes out as the correlation ID, in
    /// a header.
    /// </summary>
    private static void Describe(HttpContext context, ProblemDetails problem)
    {
        problem.Extensions.Remove("traceId");
        problem.Instance = context.Request.Path;
        if (problem.Status is { } status && Messages.TryGetValue(status, out var message))
        {
            (problem.Type, problem.Title, problem.Detail) = (ToType(message.Code), message.Title, message.Detail);
            problem.Extensions["code"] = message.Code;
        }
    }

    /// <summary>Names the fields that could not be read, in the same form as a service's own validation.</summary>
    private static ObjectResult RespondUnreadable(ActionContext context)
    {
        // The framework also reports the whole body as missing when one field in it is wrong.
        var body = context.ActionDescriptor.Parameters.FirstOrDefault(parameter => parameter.BindingInfo?.BindingSource == BindingSource.Body)?.Name;
        var fields = context.ModelState
            .Where(entry => entry.Value is { Errors.Count: > 0 } && entry.Key != body && !IsAboutWholeBody(entry.Key, entry.Value))
            .ToDictionary(entry => entry.Key.Replace(JsonRoot + ".", ""), entry => new[] { ReadMessage(entry.Value!) });
        if (fields.Count == 0)
        {
            fields["body"] = ["Send the information as JSON, with everything that is required."];
        }

        return ToResponse(context.HttpContext, Validation.ToError(fields), StatusCodes.Status400BadRequest);
    }

    /// <summary>
    /// Broken JSON is reported under the field where it breaks off, although nothing is wrong with that field. Unlike a wrong
    /// value, it carries the reader's own exception inside.
    /// </summary>
    private static bool IsAboutWholeBody(string key, ModelStateEntry entry) =>
        key is "" or JsonRoot || entry.Errors.Any(error => error.Exception is JsonException { InnerException: JsonException });

    /// <summary>The framework's own messages name types and line numbers, so only the date message is passed on.</summary>
    private static string ReadMessage(ModelStateEntry entry) =>
        entry.Errors.Any(error => error.Exception?.Message == DateJsonConverter.Message)
            ? DateJsonConverter.Message
            : "This is missing or not in the right format.";

    /// <summary>An address, as the standard asks, that says the same as the code.</summary>
    private static string ToType(string code) => $"/problems/{code.Replace('.', '-').Replace('_', '-')}";

    private static string ToFieldName(string path) => string.Join('.', path.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName));

    private sealed class UnexpectedErrorHandler(IProblemDetailsService problems, ILogger<UnexpectedErrorHandler> log) : IExceptionHandler
    {
        public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
        {
            var problem = new ProblemDetails
            {
                Status = exception switch
                {
                    BadHttpRequestException malformed => malformed.StatusCode,
                    BusyException => StatusCodes.Status503ServiceUnavailable,
                    ChangedMeanwhileException => StatusCodes.Status409Conflict,
                    _ => StatusCodes.Status500InternalServerError,
                },
            };
            if (problem.Status == StatusCodes.Status500InternalServerError)
            {
                problem.Extensions["reference"] = httpContext.TraceIdentifier;
                log.LogError(
                    exception, "Unexpected error in {Method} {Path}. Reference {Reference}", httpContext.Request.Method, httpContext.Request.Path, httpContext.TraceIdentifier);
            }

            httpContext.Response.StatusCode = problem.Status.Value;
            return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem });
        }
    }
}
