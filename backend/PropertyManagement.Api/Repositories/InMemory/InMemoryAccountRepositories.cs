using PropertyManagement.Entities;
using PropertyManagement.Services;

namespace PropertyManagement.Repositories.InMemory;

public sealed class InMemoryUserRepository(InMemoryTable<User> table) : IUserRepository
{
    public Task<User?> FindAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(table.Find(userId));

    public Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken) =>
        Task.FromResult(table.Where(user => TextFilter.Same(user.Email, email)).FirstOrDefault());

    public Task<User?> FindByMobileAsync(string mobileNumber, CancellationToken cancellationToken) =>
        Task.FromResult(table.Where(user => user.MobileNumber == mobileNumber).FirstOrDefault());

    public Task<IReadOnlyList<User>> ListPlatformTeamAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<User>>(table.Where(user => user.PlatformRole is not null || user.VoidedTeamPlaces.Count > 0));

    public Task SaveAsync(User user, CancellationToken cancellationToken) => table.SaveAsync(user.Id, user);
}

public sealed class InMemoryOrganizationRepository(InMemoryTable<Organization> table) : IOrganizationRepository
{
    private static readonly Lock AddLock = new();

    public Task<Organization?> FindAsync(int organizationId, CancellationToken cancellationToken) => Task.FromResult(table.Find(organizationId));

    public Task<IReadOnlyList<Organization>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Organization>>(table.Where(_ => true));

    public Task AddAsync(Organization organization, CancellationToken cancellationToken)
    {
        lock (AddLock)
        {
            organization.Id = table.Where(_ => true).Select(existing => existing.Id).DefaultIfEmpty().Max() + 1;
            return table.SaveAsync(organization.Id, organization);
        }
    }

    public Task UpdateAsync(Organization organization, CancellationToken cancellationToken) => table.SaveAsync(organization.Id, organization);
}

public sealed class InMemorySessionRepository(InMemoryTable<UserSession> table) : ISessionRepository
{
    public Task<UserSession?> FindAsync(Guid sessionId, CancellationToken cancellationToken) => Task.FromResult(table.Find(sessionId));

    public Task SaveAsync(UserSession session, CancellationToken cancellationToken) => table.SaveAsync(session.Id, session);

    public async Task RevokeAllAsync(Guid userId, Guid? exceptSessionId, DateTimeOffset revokedAt, CancellationToken cancellationToken)
    {
        foreach (var session in table.Where(session =>
            session.UserId == userId && session.Id != exceptSessionId && session.RevokedAt is null))
        {
            session.RevokedAt = revokedAt;
            await table.SaveAsync(session.Id, session);
        }
    }
}

public sealed class InMemoryMembershipRepository(
    InMemoryTable<Membership> table, InMemoryTable<Role> roles, ICurrentOrganization organization) : IMembershipRepository
{
    private readonly OrganizationRows<Membership> _memberships = new(table, organization);

    public Task<Membership?> FindAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(_memberships.Where(membership => membership.UserId == userId).SingleOrDefault());

    public Task<IReadOnlyList<Membership>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Membership>>(_memberships.Where(_ => true));

    public Task<IReadOnlyList<Membership>> ListForUserAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Membership>>(table.Where(membership => membership.UserId == userId));

    public Task<IReadOnlyList<Role>> ListRolesAsync(Guid userId, int organizationId, CancellationToken cancellationToken)
    {
        var roleIds = table
            .Where(membership => membership.UserId == userId && membership.OrganizationId == organizationId && membership.IsActive)
            .SelectMany(membership => membership.RoleIds)
            .ToList();
        return Task.FromResult<IReadOnlyList<Role>>(
            roles.Where(role => role.OrganizationId == organizationId && roleIds.Contains(role.Id)));
    }

    public Task SaveAsync(Membership membership, CancellationToken cancellationToken) => _memberships.SaveAsync(membership);
}

public sealed class InMemoryRoleRepository(InMemoryTable<Role> table, ICurrentOrganization organization) : IRoleRepository
{
    private readonly OrganizationRows<Role> _roles = new(table, organization);

    public Task<Role?> FindAsync(Guid roleId, CancellationToken cancellationToken) => Task.FromResult(_roles.Find(roleId));

    public Task<IReadOnlyList<Role>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Role>>(_roles.Where(_ => true));

    public Task SaveAsync(Role role, CancellationToken cancellationToken) => _roles.SaveAsync(role);
}
