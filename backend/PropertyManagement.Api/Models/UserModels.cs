using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record NewUserRequest
{
    public string? Email { get; init; }

    public string? FirstName { get; init; }

    public string? MiddleName { get; init; }

    public string? LastName { get; init; }

    /// <summary>Saved as +254712345678, however it is typed.</summary>
    public string? MobileNumber { get; init; }

    /// <summary>The user has to change it when they first sign in. Ignored if they already have an account.</summary>
    public string? InitialPassword { get; init; }

    public IReadOnlyList<Guid> RoleIds { get; init; } = [];
}

public sealed record UserRolesRequest : EditRequest
{
    public required IReadOnlyList<Guid> RoleIds { get; init; }
}

public sealed record ResetPasswordRequest(string? NewPassword);

/// <param name="FullName">The three names joined, for display.</param>
public sealed record UserResponse(
    Guid Id,
    string FirstName,
    string? MiddleName,
    string LastName,
    string FullName,
    string Email,
    string MobileNumber,
    bool IsActive,
    IReadOnlyList<RoleSummary> Roles) : EditableResponse;

/// <param name="HadAccount">True if this person already signs in for another organization and keeps their password.</param>
public sealed record AddedUserResponse(UserResponse User, bool HadAccount);

public sealed record RoleSummary(Guid Id, string Name);

public sealed record RoleRequest : EditRequest
{
    public string? Name { get; init; }

    public IReadOnlyList<string> Permissions { get; init; } = [];
}

public sealed record RoleResponse(Guid Id, string Name, bool IsAdministrator, IReadOnlyList<string> Permissions) : EditableResponse
{
    public static RoleResponse From(Role role) =>
        new(role.Id, role.Name, role.IsAdministrator, role.IsAdministrator ? Models.Permissions.All : [.. role.Permissions]) { Version = role.Version };
}
