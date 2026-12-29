using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

public interface IAccessTokenIssuer
{
    AccessToken Issue(UserSession session);
}

public interface IAuthService
{
    Task<Result<SignedIn>> SignInAsync(SignInRequest request, CancellationToken cancellationToken);

    /// <summary>Exchanges a refresh token for a new one and a new access token. Each refresh token works once.</summary>
    Task<Result<SignedIn>> RefreshAsync(string? refreshToken, CancellationToken cancellationToken);

    /// <summary>Works even after the access token has expired. Does nothing if the token is not recognised.</summary>
    Task SignOutAsync(string? refreshToken, CancellationToken cancellationToken);

    Task<Result<AuthResponse>> SwitchOrganizationAsync(int organizationId, CancellationToken cancellationToken);

    /// <summary>Also signs the user out on every other device.</summary>
    Task<Result<ProfileResponse>> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken);

    Task<ProfileResponse> GetProfileAsync(CancellationToken cancellationToken);
}

public sealed class AuthService(
    IUserRepository users,
    ISessionRepository sessions,
    IOrganizationRepository organizations,
    IMembershipRepository memberships,
    IPasswordHasher passwords,
    IAccessTokenIssuer accessTokens,
    ICurrentUser currentUser,
    TrailRecorder trail,
    ITurns turns,
    TimeProvider clock) : IAuthService
{
    private static readonly TimeSpan SessionDuration = TimeSpan.FromDays(14);
    private static readonly TimeSpan RepeatAllowance = TimeSpan.FromSeconds(30);

    // One answer for every cause, so it does not reveal which emails have accounts.
    private static readonly Error SignInFailed = Error.NotAuthenticated(
        "auth.sign_in_failed", "The email, mobile number or password is wrong, or there were too many attempts. Wait 15 minutes if you are sure they are right.");

    private static readonly Error SessionEnded = Error.NotAuthenticated("auth.session_ended", "Sign in again.");

    public async Task<Result<SignedIn>> SignInAsync(SignInRequest request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var found = await users.FindByEmailOrMobileAsync(request.EmailOrMobile?.Trim() ?? "", cancellationToken);

        // Otherwise many guesses at the same moment would count as one.
        var (user, turn) = await users.OpenAsync(turns, found, cancellationToken);
        using var _ = turn;
        if (!await users.CheckPasswordAsync(passwords, user, request.Password, now, cancellationToken))
        {
            await RecordFailedSignInAsync(user, cancellationToken);
            return SignInFailed;
        }

        var choices = await ListOrganizationsAsync(user!.Id, cancellationToken);
        var session = new UserSession
        {
            UserId = user.Id,
            OrganizationId = choices is [var only] ? only.Id : null,
            ExpiresAt = now + SessionDuration,
        };
        await RecordAsync(TrailAction.SignedIn, session, user);
        return await IssueAsync(session, user, cancellationToken);
    }

    public async Task<Result<SignedIn>> RefreshAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var (session, hash, turn) = await OpenSessionAsync(refreshToken, cancellationToken);
        using var _ = turn;
        if (session is null || session.RevokedAt is not null || session.ExpiresAt <= now)
        {
            return SessionEnded;
        }

        if (!SecretToken.Matches(hash, session.RefreshTokenHash))
        {
            // Two tabs can refresh at the same moment. The loser gets no token, but is not signed out:
            // its browser already has the new cookie and can try again.
            if (SecretToken.Matches(hash, session.PreviousRefreshTokenHash) && now - session.RefreshedAt <= RepeatAllowance)
            {
                return Error.Conflict("auth.already_refreshed", "Another tab has just refreshed this sign-in. Try again.");
            }

            // A used token has come back, so someone may have copied it. End the session for everyone holding it.
            await RevokeAsync(session, now, cancellationToken);
            return SessionEnded;
        }

        if (await users.FindAsync(session.UserId, cancellationToken) is not { } user)
        {
            return SessionEnded;
        }

        if ((await ListOrganizationsAsync(user.Id, cancellationToken)).All(choice => choice.Id != session.OrganizationId))
        {
            session.OrganizationId = null;
        }

        return await IssueAsync(session, user, cancellationToken);
    }

    public async Task SignOutAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        var (session, hash, turn) = await OpenSessionAsync(refreshToken, cancellationToken);
        using var _ = turn;
        if (session is { RevokedAt: null } && (SecretToken.Matches(hash, session.RefreshTokenHash) || SecretToken.Matches(hash, session.PreviousRefreshTokenHash)))
        {
            await RevokeAsync(session, clock.GetUtcNow(), cancellationToken);
            await RecordAsync(TrailAction.SignedOut, session, (await users.FindAsync(session.UserId, cancellationToken))!);
        }
    }

    public async Task<Result<AuthResponse>> SwitchOrganizationAsync(int organizationId, CancellationToken cancellationToken)
    {
        if ((await ListOrganizationsAsync(currentUser.Id, cancellationToken)).All(choice => choice.Id != organizationId))
        {
            return Error.NotFound("organization.not_found", "This organization was not found.");
        }

        using var turn = await turns.WaitAsync(TurnFor.Account(currentUser.Id), cancellationToken);
        var session = (await sessions.FindAsync(currentUser.SessionId, cancellationToken))!;
        if (session.RevokedAt is not null)
        {
            return SessionEnded;
        }

        session.OrganizationId = organizationId;
        await sessions.SaveAsync(session, cancellationToken);

        var user = (await users.FindAsync(session.UserId, cancellationToken))!;
        await RecordAsync(TrailAction.SignedIn, session, user);
        return await ToResponseAsync(session, user, cancellationToken);
    }

    public async Task<Result<ProfileResponse>> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        using var turn = await turns.WaitAsync(TurnFor.Account(currentUser.Id), cancellationToken);
        var user = (await users.FindAsync(currentUser.Id, cancellationToken))!;

        var check = new Validation();
        var newPassword = PasswordRules.Read(check, nameof(request.NewPassword), request.NewPassword, user.Email);
        check.Check(passwords.Verify(user.PasswordHash, request.CurrentPassword ?? ""), nameof(request.CurrentPassword), "This is not your current password.");
        check.Check(request.NewPassword != request.CurrentPassword, nameof(request.NewPassword), "Choose a different password.");
        if (check.Failed)
        {
            return check.ToError();
        }

        user.PasswordHash = passwords.Hash(newPassword);
        user.MustChangePassword = false;
        await users.SaveAsync(user, cancellationToken);
        await sessions.RevokeAllAsync(user.Id, currentUser.SessionId, clock.GetUtcNow(), cancellationToken);
        return await GetProfileAsync(cancellationToken);
    }

    public async Task<ProfileResponse> GetProfileAsync(CancellationToken cancellationToken)
    {
        var session = (await sessions.FindAsync(currentUser.SessionId, cancellationToken))!;
        var user = (await users.FindAsync(session.UserId, cancellationToken))!;
        return await ToProfileAsync(session, user, cancellationToken);
    }

    private async Task<SignedIn> IssueAsync(UserSession session, User user, CancellationToken cancellationToken)
    {
        var (refreshToken, hash) = SecretToken.Create(session.Id);
        session.PreviousRefreshTokenHash = session.RefreshTokenHash;
        session.RefreshTokenHash = hash;
        session.RefreshedAt = clock.GetUtcNow();
        await sessions.SaveAsync(session, cancellationToken);

        return new SignedIn(await ToResponseAsync(session, user, cancellationToken), refreshToken, session.ExpiresAt);
    }

    private async Task<AuthResponse> ToResponseAsync(UserSession session, User user, CancellationToken cancellationToken)
    {
        var token = accessTokens.Issue(session);
        return new AuthResponse(token.Value, token.ExpiresAt, await ToProfileAsync(session, user, cancellationToken));
    }

    private async Task<ProfileResponse> ToProfileAsync(UserSession session, User user, CancellationToken cancellationToken)
    {
        var choices = await ListOrganizationsAsync(user.Id, cancellationToken);
        var permissions = session.OrganizationId is { } organizationId && !user.MustChangePassword
            ? (await memberships.ListRolesAsync(user.Id, organizationId, cancellationToken)).SelectMany(RolePermissions.Of).Distinct()
            : [];

        return new ProfileResponse(
            user.Id,
            user.Email,
            user.FirstName,
            user.MiddleName,
            user.LastName,
            user.FullName,
            user.MobileNumber,
            user.PlatformRole,
            user.MustChangePassword,
            choices.FirstOrDefault(choice => choice.Id == session.OrganizationId),
            choices,
            [.. permissions.Order()]);
    }

    private async Task<IReadOnlyList<OrganizationChoice>> ListOrganizationsAsync(Guid userId, CancellationToken cancellationToken)
    {
        List<OrganizationChoice> choices = [];
        foreach (var membership in await memberships.ListForUserAsync(userId, cancellationToken))
        {
            if (membership.IsActive
                && await organizations.FindAsync(membership.OrganizationId, cancellationToken) is { IsActive: true } organization)
            {
                choices.Add(OrganizationChoice.From(organization));
            }
        }

        return [.. choices.OrderBy(choice => choice.Name)];
    }

    /// <summary>
    /// Finds a session once its user's turn has come. Otherwise a sign-out or a password reset could be undone by a refresh
    /// that started just before it.
    /// </summary>
    private async Task<(UserSession? Session, string Hash, IDisposable? Turn)> OpenSessionAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (SecretToken.Read(refreshToken) is not var (sessionId, hash) || await sessions.FindAsync(sessionId, cancellationToken) is not { } found)
        {
            return (null, "", null);
        }

        var turn = await turns.WaitAsync(TurnFor.Account(found.UserId), cancellationToken);
        return (await sessions.FindAsync(sessionId, cancellationToken), hash, turn);
    }

    /// <summary>Someone who works for several clients is recorded once they choose one, in that client's trail.</summary>
    private Task RecordAsync(TrailAction action, UserSession session, User user) =>
        session.OrganizationId is null && user.PlatformRole is null
            ? Task.CompletedTask
            : trail.RecordSignInAsync(action, user, session.OrganizationId);

    /// <summary>No organization is chosen yet, so each one the account works for is told.</summary>
    private async Task RecordFailedSignInAsync(User? user, CancellationToken cancellationToken)
    {
        if (user is null)
        {
            return;
        }

        foreach (var organizationId in (await ListOrganizationsAsync(user.Id, cancellationToken)).Select(choice => (int?)choice.Id).DefaultIfEmpty())
        {
            await trail.RecordSignInAsync(TrailAction.SignInFailed, user, organizationId);
        }
    }

    private Task RevokeAsync(UserSession session, DateTimeOffset now, CancellationToken cancellationToken)
    {
        session.RevokedAt = now;
        return sessions.SaveAsync(session, cancellationToken);
    }
}
