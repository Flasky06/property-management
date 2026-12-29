using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PropertyManagement.Models;
using PropertyManagement.Security;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/auth")]
[Tags("Sign-in")]
[Authorize]
public sealed class AuthController(IAuthService auth) : ApiController
{
    private const string RefreshCookie = "refresh_token";

    [HttpPost("sign-in")]
    [AllowAnonymous]
    [EnableRateLimiting(SecuritySetup.SignInLimit)]
    [EndpointSummary("Sign in. Returns an access token and sets the refresh cookie")]
    public async Task<ActionResult<AuthResponse>> SignIn(
        SignInRequest request, CancellationToken cancellationToken) =>
        RespondSignedIn(await auth.SignInAsync(request, cancellationToken));

    [HttpPost("refresh")]
    [AllowAnonymous]
    [EndpointSummary("Get a new access token using the refresh cookie")]
    public async Task<ActionResult<AuthResponse>> Refresh(
        CancellationToken cancellationToken) =>
        RespondSignedIn(await auth.RefreshAsync(Request.Cookies[RefreshCookie], cancellationToken));

    [HttpPost("sign-out")]
    [AllowAnonymous]
    [EndpointSummary("Sign out on this device")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult> SignOut(
        CancellationToken cancellationToken)
    {
        await auth.SignOutAsync(Request.Cookies[RefreshCookie], cancellationToken);
        Response.Cookies.Delete(RefreshCookie, CookieOptions(expires: null));
        return NoContent();
    }

    [HttpGet("me")]
    [EndpointSummary("Who is signed in, where, and what they may do")]
    public async Task<ActionResult<ProfileResponse>> Me(
        CancellationToken cancellationToken) =>
        await auth.GetProfileAsync(cancellationToken);

    [HttpPost("switch-organization")]
    [EndpointSummary("Work in another of your organizations. Returns a new access token")]
    public async Task<ActionResult<AuthResponse>> SwitchOrganization(
        SwitchOrganizationRequest request, CancellationToken cancellationToken) =>
        Respond(await auth.SwitchOrganizationAsync(request.OrganizationId, cancellationToken));

    [HttpPost("change-password")]
    [EndpointSummary("Change your password and sign out your other devices")]
    public async Task<ActionResult<ProfileResponse>> ChangePassword(
        ChangePasswordRequest request, CancellationToken cancellationToken) =>
        Respond(await auth.ChangePasswordAsync(request, cancellationToken));

    private ActionResult<AuthResponse> RespondSignedIn(Result<SignedIn> result)
    {
        if (!result.IsSuccess)
        {
            return Failure(result.Error);
        }

        Response.Cookies.Append(
            RefreshCookie, result.Value.RefreshToken, CookieOptions(result.Value.RefreshTokenExpiresAt));
        return result.Value.Response;
    }

    /// <summary>Scripts cannot read this cookie, other sites cannot send it, and only these endpoints receive it.</summary>
    private static CookieOptions CookieOptions(DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = "/api/v1/auth",
        Expires = expires,
    };
}
