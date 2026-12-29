using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using PropertyManagement.Controllers;
using PropertyManagement.Models;
using PropertyManagement.Repositories;
using PropertyManagement.Services;

namespace PropertyManagement.Security;

/// <summary>
/// For requests that create money records. If the connection drops, the client cannot know whether the payment was saved. It
/// can send the request again with the same Idempotency-Key header, and gets the first answer instead of a second payment.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SafeToRetryAttribute : Attribute, IFilterFactory
{
    public const string Header = "Idempotency-Key";
    public const int MaxKeyLength = 100;

    public bool IsReusable => false;

    public IFilterMetadata CreateInstance(IServiceProvider serviceProvider) => ActivatorUtilities.CreateInstance<SafeToRetryFilter>(serviceProvider);
}

/// <summary>Runs inside <see cref="OneChangeAtATime"/>, so a retry that arrives early waits for the first request to finish.</summary>
internal sealed class SafeToRetryFilter(
    ISavedAnswerRepository answers,
    ICurrentUser user,
    CurrentOrganization organization,
    IOptions<JsonOptions> json,
    TimeProvider clock) : IAsyncActionFilter
{
    private static readonly Error InvalidKey = new(
        ErrorKind.Validation, "idempotency.invalid_key", $"The {SafeToRetryAttribute.Header} header needs 1 to {SafeToRetryAttribute.MaxKeyLength} characters.");

    private static readonly Error KeyAlreadyUsed = new(
        ErrorKind.Validation, "idempotency.key_already_used", $"This {SafeToRetryAttribute.Header} was used for a different request. Use a new one for each payment or other action.");

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        if (!http.Request.Headers.TryGetValue(SafeToRetryAttribute.Header, out var header))
        {
            await next();
            return;
        }

        var key = header.ToString();
        if (key.Length is 0 or > SafeToRetryAttribute.MaxKeyLength)
        {
            context.Result = ErrorResponses.ToResponse(http, InvalidKey, StatusCodes.Status400BadRequest);
            return;
        }

        var fingerprint = GetFingerprint(context);
        if (await answers.FindAsync(user.Id, key, http.RequestAborted) is { } saved)
        {
            context.Result = saved.Fingerprint == fingerprint
                ? Repeat(http, saved)
                : ErrorResponses.ToResponse(http, KeyAlreadyUsed, StatusCodes.Status422UnprocessableEntity);
            return;
        }

        // A refused request changed nothing, so it can be corrected and sent again with the same key.
        var done = await next();
        if (done.Result is ObjectResult { Value: { } value, StatusCode: null or (>= 200 and < 300) } answer)
        {
            await answers.SaveAsync(
                user.Id,
                key,
                new SavedAnswer(fingerprint, answer.StatusCode ?? StatusCodes.Status200OK, ToJson(value), GetLocation(context, answer), clock.GetUtcNow()),
                CancellationToken.None);
        }
    }

    private static ContentResult Repeat(HttpContext http, SavedAnswer saved)
    {
        if (saved.Location is not null)
        {
            http.Response.Headers.Location = saved.Location;
        }

        return new ContentResult { StatusCode = saved.Status, Content = saved.Json, ContentType = "application/json; charset=utf-8" };
    }

    private static string? GetLocation(ActionExecutingContext context, ObjectResult answer) =>
        answer is CreatedAtActionResult created && context.Controller is ControllerBase controller
            ? controller.Url.Action(
                created.ActionName, created.ControllerName, created.RouteValues, context.HttpContext.Request.Scheme, context.HttpContext.Request.Host.Value)
            : null;

    private string GetFingerprint(ActionExecutingContext context)
    {
        var sent = context.ActionArguments.Values.Where(argument => argument is not (null or CancellationToken)).Select(argument => ToJson(argument!));
        var request = $"{organization.ChosenId} {context.HttpContext.Request.Method} {context.HttpContext.Request.Path} {string.Join(' ', sent)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request)));
    }

    private string ToJson(object value) => JsonSerializer.Serialize(value, value.GetType(), json.Value.JsonSerializerOptions);
}
