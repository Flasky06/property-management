using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record SignInRequest
{
    /// <summary>An email address, or a mobile number in any common form, such as 0712 345 678.</summary>
    public string? EmailOrMobile { get; init; }

    public string? Password { get; init; }
}

public sealed record ChangePasswordRequest
{
    public string? CurrentPassword { get; init; }

    public string? NewPassword { get; init; }
}

public sealed record SwitchOrganizationRequest
{
    public required int OrganizationId { get; init; }
}

public sealed record AccessToken(string Value, DateTimeOffset ExpiresAt);

/// <param name="AccessToken">Send as "Authorization: Bearer ...". Keep it in memory only.</param>
public sealed record AuthResponse(string AccessToken, DateTimeOffset AccessTokenExpiresAt, ProfileResponse Profile);

/// <param name="FullName">The three names joined, for display.</param>
/// <param name="Organization">The one being worked in. Empty if the user has several and has not chosen.</param>
/// <param name="Permissions">For showing or hiding buttons. The API checks them again on every request.</param>
public sealed record ProfileResponse(
    Guid UserId,
    string Email,
    string FirstName,
    string? MiddleName,
    string LastName,
    string FullName,
    string MobileNumber,
    PlatformRole? PlatformRole,
    bool MustChangePassword,
    OrganizationChoice? Organization,
    IReadOnlyList<OrganizationChoice> Organizations,
    IReadOnlyList<string> Permissions);

public sealed record OrganizationChoice(int Id, string Name)
{
    public static OrganizationChoice From(Organization organization) => new(organization.Id, organization.Name);
}

/// <summary>A new sign-in or refresh. The refresh token goes in a cookie, never in the response body.</summary>
public sealed record SignedIn(AuthResponse Response, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt);
