using PropertyManagement.Entities;

namespace PropertyManagement.Repositories;

// Users, organizations and sessions belong to the platform, so these three are not limited to the
// current organization. Only sign-in, access checks and user management should use them.

public interface IUserRepository
{
    Task<User?> FindAsync(Guid userId, CancellationToken cancellationToken);

    Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    /// <param name="mobileNumber">With the country code, as it is saved.</param>
    Task<User?> FindByMobileAsync(string mobileNumber, CancellationToken cancellationToken);

    /// <summary>Includes people who were taken off the team.</summary>
    Task<IReadOnlyList<User>> ListPlatformTeamAsync(CancellationToken cancellationToken);

    Task SaveAsync(User user, CancellationToken cancellationToken);
}

public interface IOrganizationRepository
{
    Task<Organization?> FindAsync(int organizationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Organization>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Saves a new organization and gives it an ID.</summary>
    Task AddAsync(Organization organization, CancellationToken cancellationToken);

    Task UpdateAsync(Organization organization, CancellationToken cancellationToken);
}

public interface ISessionRepository
{
    Task<UserSession?> FindAsync(Guid sessionId, CancellationToken cancellationToken);

    Task SaveAsync(UserSession session, CancellationToken cancellationToken);

    /// <summary>Signs the user out everywhere, except in one session if given.</summary>
    Task RevokeAllAsync(Guid userId, Guid? exceptSessionId, DateTimeOffset revokedAt, CancellationToken cancellationToken);
}

public interface IMembershipRepository
{
    /// <summary>The user's place in the current organization.</summary>
    Task<Membership?> FindAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Everyone in the current organization.</summary>
    Task<IReadOnlyList<Membership>> ListAsync(CancellationToken cancellationToken);

    // The next two look outside the current organization, because sign-in happens before there is one.

    /// <summary>The user's place in every organization.</summary>
    Task<IReadOnlyList<Membership>> ListForUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The roles a user holds in the given organization.</summary>
    Task<IReadOnlyList<Role>> ListRolesAsync(Guid userId, int organizationId, CancellationToken cancellationToken);

    Task SaveAsync(Membership membership, CancellationToken cancellationToken);
}

public interface IRoleRepository
{
    Task<Role?> FindAsync(Guid roleId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Role>> ListAsync(CancellationToken cancellationToken);

    Task SaveAsync(Role role, CancellationToken cancellationToken);
}
