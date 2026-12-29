using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

public sealed record Access(Guid UserId, Guid SessionId, PlatformRole? PlatformRole, IReadOnlyCollection<string> Permissions);

public interface IAccessService
{
    /// <summary>
    /// Works out what a session may do right now and sets the current user and organization. Returns null if
    /// it may do nothing. Runs on every request, so signing out, suspending or changing a role acts at once.
    /// </summary>
    Task<Access?> OpenAsync(Guid sessionId, CancellationToken cancellationToken);
}

public sealed class AccessService(
    ISessionRepository sessions,
    IUserRepository users,
    IOrganizationRepository organizations,
    IMembershipRepository memberships,
    IRoleRepository roles,
    CurrentOrganization currentOrganization,
    CurrentUser currentUser,
    TrailActor trailActor,
    TimeProvider clock) : IAccessService
{
    public async Task<Access?> OpenAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        if (await sessions.FindAsync(sessionId, cancellationToken) is not { RevokedAt: null } session
            || session.ExpiresAt <= clock.GetUtcNow()
            || await users.FindAsync(session.UserId, cancellationToken) is not { } user)
        {
            return null;
        }

        IReadOnlyCollection<string> permissions = [];
        if (session.OrganizationId is { } organizationId)
        {
            if (await organizations.FindAsync(organizationId, cancellationToken) is not { IsActive: true } organization)
            {
                return null;
            }

            currentOrganization.Use(organization);
            if (await memberships.FindAsync(user.Id, cancellationToken) is not { IsActive: true } membership)
            {
                return null;
            }

            permissions = user.MustChangePassword
                ? []
                : RolePermissions.Combine(await roles.ListAsync(cancellationToken), membership.RoleIds);
        }

        var access = new Access(user.Id, session.Id, user.MustChangePassword ? null : user.PlatformRole, permissions);
        currentUser.Use(access);
        trailActor.Use(user.Id, session.OrganizationId);
        return access;
    }
}

internal static class RolePermissions
{
    public static IReadOnlyCollection<string> Combine(IEnumerable<Role> roles, IReadOnlyCollection<Guid> roleIds) =>
        [.. roles.Where(role => roleIds.Contains(role.Id)).SelectMany(Of).Distinct()];

    public static IReadOnlyCollection<string> Of(Role role) => role.IsAdministrator ? Permissions.All : role.Permissions;

    /// <summary>Whether the user holds all of these. Nobody may give out, or take over, access they do not have.</summary>
    public static bool Covers(this ICurrentUser user, IEnumerable<string> permissions) => !permissions.Except(user.Permissions).Any();
}
