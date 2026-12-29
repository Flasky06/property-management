using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>For the Super Admin. Manages the people who onboard clients.</summary>
public interface IPlatformTeamService
{
    Task<IReadOnlyList<TeamMemberResponse>> ListAsync(bool includeVoided, CancellationToken cancellationToken);

    Task<Result<TeamMemberResponse>> AddAsync(NewTeamMemberRequest request, CancellationToken cancellationToken);

    /// <summary>Takes someone off the team from their next request on. Their account and the reason are kept.</summary>
    Task<Result<TeamMemberResponse>> VoidAsync(Guid userId, string? reason, CancellationToken cancellationToken);

    /// <summary>Sets a temporary password, unlocks the account and signs them out everywhere.</summary>
    Task<Result<TeamMemberResponse>> ResetPasswordAsync(Guid userId, string? newPassword, CancellationToken cancellationToken);
}

public sealed class PlatformTeamService(
    IUserRepository users,
    IMembershipRepository memberships,
    ISessionRepository sessions,
    IPasswordHasher passwords,
    Voiding voiding,
    ITurns turns,
    TimeProvider clock) : IPlatformTeamService
{
    private static readonly Error NotFound = Error.NotFound("team_member.not_found", "This team member was not found.");

    public async Task<IReadOnlyList<TeamMemberResponse>> ListAsync(bool includeVoided, CancellationToken cancellationToken) =>
        [.. (await users.ListPlatformTeamAsync(cancellationToken))
            .Where(user => includeVoided || user.PlatformRole is not null)
            .OrderBy(user => user.FullName)
            .Select(TeamMemberResponse.From)];

    public async Task<Result<TeamMemberResponse>> AddAsync(NewTeamMemberRequest request, CancellationToken cancellationToken)
    {
        using var turn = await turns.WaitAsync(TurnFor.NewAccounts, cancellationToken);
        var account = await users.FindOrPrepareAsync(
            passwords,
            new Validation(),
            new AccountDetails(
                request.FirstName, request.MiddleName, request.LastName, request.Email, request.MobileNumber, request.InitialPassword),
            prefix: "",
            cancellationToken);
        if (!account.IsSuccess)
        {
            return account.Error;
        }

        // Someone who already has an account may be signing in with it right now.
        var (existing, accountTurn) = await users.OpenAsync(turns, account.Value.User, cancellationToken);
        using var _ = accountTurn;
        var user = existing ?? account.Value.User;
        if (await FindProblemAsync(user, memberships, cancellationToken) is { } problem)
        {
            return problem;
        }

        user.PlatformRole = PlatformRole.TeamMember;
        await users.SaveAsync(user, cancellationToken);
        return TeamMemberResponse.From(user);
    }

    public async Task<Result<TeamMemberResponse>> VoidAsync(Guid userId, string? reason, CancellationToken cancellationToken)
    {
        using var turn = await turns.WaitAsync(TurnFor.Account(userId), cancellationToken);
        if (await FindMemberAsync(userId, cancellationToken) is not { } user)
        {
            return NotFound;
        }

        var voided = voiding.Create(reason);
        if (!voided.IsSuccess)
        {
            return voided.Error;
        }

        user.PlatformRole = null;
        user.VoidedTeamPlaces.Add(voided.Value);
        await users.SaveAsync(user, cancellationToken);
        return TeamMemberResponse.From(user);
    }

    public async Task<Result<TeamMemberResponse>> ResetPasswordAsync(Guid userId, string? newPassword, CancellationToken cancellationToken)
    {
        using var turn = await turns.WaitAsync(TurnFor.Account(userId), cancellationToken);
        if (await FindMemberAsync(userId, cancellationToken) is not { } user)
        {
            return NotFound;
        }

        // Otherwise this would be a way into the client's data.
        if (await BelongsToAClientAsync(user, memberships, cancellationToken))
        {
            return UserAccounts.PasswordIsTheirOwn;
        }

        return await users.ResetPasswordAsync(sessions, passwords, user, newPassword, clock.GetUtcNow(), cancellationToken) is { } error
            ? error
            : TeamMemberResponse.From(user);
    }

    /// <summary>Whether this user is on the team already, or cannot be. Team members keep their work apart from any client's.</summary>
    internal static async Task<Error?> FindProblemAsync(User user, IMembershipRepository memberships, CancellationToken cancellationToken)
    {
        if (user.PlatformRole is not null)
        {
            return Error.Conflict("team_member.already_added", "This person is already on the team.");
        }

        return await BelongsToAClientAsync(user, memberships, cancellationToken)
            ? Error.Conflict(
                "team_member.belongs_to_a_client", "This person already has an account with a client. Use a separate email and mobile number for the team.")
            : null;
    }

    /// <summary>Leaves out the Super Admin, who cannot be voided or reset here.</summary>
    private async Task<User?> FindMemberAsync(Guid userId, CancellationToken cancellationToken) =>
        await users.FindAsync(userId, cancellationToken) is { PlatformRole: PlatformRole.TeamMember } user ? user : null;

    private static async Task<bool> BelongsToAClientAsync(User user, IMembershipRepository memberships, CancellationToken cancellationToken) =>
        (await memberships.ListForUserAsync(user.Id, cancellationToken)).Count > 0;
}
