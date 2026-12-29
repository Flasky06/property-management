using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record NewTeamMemberRequest
{
    public string? FirstName { get; init; }

    public string? MiddleName { get; init; }

    public string? LastName { get; init; }

    public string? Email { get; init; }

    public string? MobileNumber { get; init; }

    /// <summary>They have to change it when they first sign in.</summary>
    public string? InitialPassword { get; init; }
}

/// <param name="PlatformRole">Empty if they are no longer on the team.</param>
/// <param name="Voided">Each time they were taken off the team.</param>
public sealed record TeamMemberResponse(
    Guid Id,
    string FirstName,
    string? MiddleName,
    string LastName,
    string FullName,
    string Email,
    string MobileNumber,
    PlatformRole? PlatformRole,
    IReadOnlyList<VoidedResponse> Voided)
{
    public static TeamMemberResponse From(User user) => new(
        user.Id,
        user.FirstName,
        user.MiddleName,
        user.LastName,
        user.FullName,
        user.Email,
        user.MobileNumber,
        user.PlatformRole,
        [.. user.VoidedTeamPlaces.Select(voided => VoidedResponse.From(voided)!)]);
}
