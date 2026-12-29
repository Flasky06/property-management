using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>Manages who can work in the current organization.</summary>
public interface IUserService
{
    Task<IReadOnlyList<UserResponse>> ListAsync(CancellationToken cancellationToken);

    Task<Result<AddedUserResponse>> AddAsync(NewUserRequest request, CancellationToken cancellationToken);

    Task<Result<UserResponse>> SetRolesAsync(Guid userId, UserRolesRequest request, CancellationToken cancellationToken);

    /// <summary>Turns this organization's access on or off. The user's other organizations are not affected.</summary>
    Task<Result<UserResponse>> SetActiveAsync(Guid userId, bool isActive, CancellationToken cancellationToken);

    /// <summary>Sets a temporary password, unlocks the account and signs the user out everywhere.</summary>
    Task<Result<UserResponse>> ResetPasswordAsync(Guid userId, string? newPassword, CancellationToken cancellationToken);
}

public sealed class UserService(
    IUserRepository users,
    IMembershipRepository memberships,
    IRoleRepository roles,
    ISessionRepository sessions,
    IPasswordHasher passwords,
    ICurrentUser currentUser,
    ICurrentOrganization organization,
    ITurns turns,
    TimeProvider clock) : IUserService
{
    private static readonly Error NotFound = Error.NotFound("user.not_found", "This user was not found.");

    private static readonly Error LastAdministrator = Error.Conflict(
        "user.last_administrator", "The organization needs at least one active administrator.");

    public async Task<IReadOnlyList<UserResponse>> ListAsync(CancellationToken cancellationToken)
    {
        var allRoles = await roles.ListAsync(cancellationToken);
        List<UserResponse> responses = [];
        foreach (var membership in await memberships.ListAsync(cancellationToken))
        {
            responses.Add(await ToResponseAsync(membership, allRoles, cancellationToken));
        }

        return [.. responses.OrderBy(user => user.FullName)];
    }

    public async Task<Result<AddedUserResponse>> AddAsync(NewUserRequest request, CancellationToken cancellationToken)
    {
        using var turn = await turns.WaitAsync(TurnFor.NewAccounts, cancellationToken);
        var allRoles = await roles.ListAsync(cancellationToken);

        var check = new Validation();
        check.Roles(request.RoleIds, allRoles);
        var account = await users.FindOrPrepareAsync(
            passwords,
            check,
            new AccountDetails(
                request.FirstName, request.MiddleName, request.LastName, request.Email, request.MobileNumber, request.InitialPassword),
            prefix: "",
            cancellationToken);
        if (!account.IsSuccess)
        {
            return account.Error;
        }

        if (!currentUser.Covers(RolePermissions.Combine(allRoles, request.RoleIds)))
        {
            return UserAccounts.BeyondYourAccess;
        }

        var (user, hadAccount) = account.Value;
        if (await memberships.FindAsync(user.Id, cancellationToken) is not null)
        {
            return UserAccounts.AlreadyAdded;
        }

        if (!hadAccount)
        {
            await users.SaveAsync(user, cancellationToken);
        }

        var membership = new Membership { OrganizationId = organization.Id, UserId = user.Id, RoleIds = [.. request.RoleIds.Distinct()] };
        await memberships.SaveAsync(membership, cancellationToken);
        return new AddedUserResponse(await ToResponseAsync(membership, allRoles, cancellationToken), hadAccount);
    }

    public Task<Result<UserResponse>> SetRolesAsync(Guid userId, UserRolesRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(userId, async (membership, allRoles) =>
        {
            if (membership.ChangedSince(request.Version))
            {
                return Versions.Changed;
            }

            var roleIds = request.RoleIds;
            var check = new Validation();
            check.Roles(roleIds, allRoles);
            if (check.Failed)
            {
                return check.ToError();
            }

            if (!currentUser.Covers(RolePermissions.Combine(allRoles, roleIds)))
            {
                return UserAccounts.BeyondYourAccess;
            }

            if (!IsAdministrator(roleIds, allRoles) && await IsLastAdministratorAsync(membership, allRoles, cancellationToken))
            {
                return LastAdministrator;
            }

            membership.RoleIds = [.. roleIds.Distinct()];
            return null;
        }, cancellationToken);

    public Task<Result<UserResponse>> SetActiveAsync(Guid userId, bool isActive, CancellationToken cancellationToken) =>
        ChangeAsync(userId, async (membership, allRoles) =>
        {
            if (!isActive && await IsLastAdministratorAsync(membership, allRoles, cancellationToken))
            {
                return LastAdministrator;
            }

            membership.IsActive = isActive;
            return null;
        }, cancellationToken);

    public Task<Result<UserResponse>> ResetPasswordAsync(Guid userId, string? newPassword, CancellationToken cancellationToken) =>
        ChangeAsync(userId, async (_, _) =>
        {
            if (userId == currentUser.Id)
            {
                return Error.Conflict("user.is_you", "Use change password for your own account.");
            }

            // Otherwise one organization's administrator could sign in to another organization as this person.
            using var turn = await turns.WaitAsync(TurnFor.Account(userId), cancellationToken);
            var user = (await users.FindAsync(userId, cancellationToken))!;
            return user.PlatformRole is not null || (await memberships.ListForUserAsync(userId, cancellationToken)).Count > 1
                ? UserAccounts.PasswordIsTheirOwn
                : await users.ResetPasswordAsync(sessions, passwords, user, newPassword, clock.GetUtcNow(), cancellationToken);
        }, cancellationToken);

    private async Task<Result<UserResponse>> ChangeAsync(
        Guid userId, Func<Membership, IReadOnlyList<Role>, Task<Error?>> change, CancellationToken cancellationToken)
    {
        if (await memberships.FindAsync(userId, cancellationToken) is not { } membership)
        {
            return NotFound;
        }

        var allRoles = await roles.ListAsync(cancellationToken);
        if (!currentUser.Covers(RolePermissions.Combine(allRoles, membership.RoleIds)))
        {
            return UserAccounts.BeyondYourAccess;
        }

        if (await change(membership, allRoles) is { } error)
        {
            return error;
        }

        await memberships.SaveAsync(membership, cancellationToken);
        return await ToResponseAsync(membership, allRoles, cancellationToken);
    }

    private static bool IsAdministrator(IReadOnlyCollection<Guid> roleIds, IReadOnlyList<Role> allRoles) =>
        allRoles.Any(role => role.IsAdministrator && roleIds.Contains(role.Id));

    private async Task<bool> IsLastAdministratorAsync(
        Membership membership, IReadOnlyList<Role> allRoles, CancellationToken cancellationToken) =>
        membership.IsActive
        && IsAdministrator(membership.RoleIds, allRoles)
        && !(await memberships.ListAsync(cancellationToken)).Any(other =>
            other.Id != membership.Id && other.IsActive && IsAdministrator(other.RoleIds, allRoles));

    private async Task<UserResponse> ToResponseAsync(
        Membership membership, IReadOnlyList<Role> allRoles, CancellationToken cancellationToken)
    {
        var user = (await users.FindAsync(membership.UserId, cancellationToken))!;
        return new UserResponse(
            user.Id,
            user.FirstName,
            user.MiddleName,
            user.LastName,
            user.FullName,
            user.Email,
            user.MobileNumber,
            membership.IsActive,
            [.. allRoles.Where(role => membership.RoleIds.Contains(role.Id)).OrderBy(role => role.Name).Select(role => new RoleSummary(role.Id, role.Name))])
        {
            Version = membership.Version,
        };
    }
}
