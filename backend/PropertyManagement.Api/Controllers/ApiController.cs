using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;

namespace PropertyManagement.Controllers;

/// <summary>
/// Turns service results into HTTP responses, so every controller answers in the same way. Browsers keep no copy, because
/// answers have personal and financial details.
/// </summary>
[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest, "application/problem+json")]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden, "application/problem+json")]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound, "application/problem+json")]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict, "application/problem+json")]
public abstract class ApiController : ControllerBase
{
    protected ActionResult<T> Respond<T>(Result<T> result) =>
        result.IsSuccess ? Ok(result.Value) : Failure(result.Error);

    protected ActionResult<T> RespondCreated<T>(Result<T> result, string getAction, Func<T, object> routeValues) =>
        result.IsSuccess ? CreatedAtAction(getAction, routeValues(result.Value), result.Value) : Failure(result.Error);

    protected ActionResult Failure(Error error)
    {
        var status = error.Kind switch
        {
            ErrorKind.Validation => StatusCodes.Status400BadRequest,
            ErrorKind.NotAuthenticated => StatusCodes.Status401Unauthorized,
            ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
            ErrorKind.NotFound => StatusCodes.Status404NotFound,
            ErrorKind.Conflict => StatusCodes.Status409Conflict,
            _ => throw new InvalidOperationException($"There is no HTTP status for {error.Kind}."),
        };

        return ErrorResponses.ToResponse(HttpContext, error, status);
    }
}
