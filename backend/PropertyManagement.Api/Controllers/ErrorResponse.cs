using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace PropertyManagement.Controllers;

/// <summary>
/// The standard format for errors (RFC 9457) with three additions. Show "detail" to the user, and let the program decide by
/// "code".
/// </summary>
public sealed class ErrorResponse : ProblemDetails
{
    /// <summary>Such as payment.not_found. Never changes once released.</summary>
    public required string Code { get; init; }

    /// <summary>Only if the information sent was wrong: what is wrong with each field, by its name in the request.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string[]>? Errors { get; init; }

    /// <summary>Only for an unexpected error: what to look for in the server's log. The same as the X-Correlation-ID header.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reference { get; init; }
}
