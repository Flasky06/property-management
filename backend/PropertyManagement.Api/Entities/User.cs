namespace PropertyManagement.Entities;

/// <summary>Someone who can sign in. One user can belong to several organizations.</summary>
public sealed class User : IVersioned
{
    public Guid Id { get; init; } = EntityId.New();

    /// <summary>Always lower case. Belongs to one user only.</summary>
    public required string Email { get; init; }

    public required string FirstName { get; set; }

    public string? MiddleName { get; set; }

    public required string LastName { get; set; }

    public string FullName => PersonName.Join(FirstName, MiddleName, LastName);

    /// <summary>Always with the country code, such as +254712345678. Belongs to one user only, because it can be used to sign in.</summary>
    public required string MobileNumber { get; set; }

    /// <summary>True once the person has accepted an invitation sent there. False again if someone else resets the password.</summary>
    public bool IsEmailConfirmed { get; set; }

    /// <summary>The same, for an invitation sent by text.</summary>
    public bool IsMobileConfirmed { get; set; }

    [HiddenInTrail("password")]
    public string PasswordHash { get; set; } = "";

    /// <summary>Set when someone else chose the password. Until it is changed the user can do nothing else.</summary>
    public bool MustChangePassword { get; set; }

    /// <summary>Set for people who run the platform. Gives no access to any organization's data.</summary>
    public PlatformRole? PlatformRole { get; set; }

    /// <summary>One for each time they were taken off the platform team.</summary>
    public List<Voided> VoidedTeamPlaces { get; init; } = [];

    [NotInTrail]
    public int FailedSignIns { get; set; }

    [NotInTrail]
    public DateTimeOffset? LockedUntil { get; set; }

    /// <inheritdoc/>
    [NotInTrail]
    public int Version { get; set; }
}

/// <summary>A user's place in one organization.</summary>
public sealed class Membership : OrganizationEntity
{
    public required Guid UserId { get; init; }

    public List<Guid> RoleIds { get; set; } = [];

    public bool IsActive { get; set; } = true;
}

/// <summary>A named set of permissions within one organization.</summary>
public sealed class Role : OrganizationEntity
{
    public string Name { get; set; } = "";

    public List<string> Permissions { get; set; } = [];

    /// <summary>Has every permission, including ones added later, and cannot be edited.</summary>
    public bool IsAdministrator { get; init; }
}

/// <summary>One sign-in on one device.</summary>
[NotInTrail]
public sealed class UserSession
{
    public Guid Id { get; init; } = EntityId.New();

    public required Guid UserId { get; init; }

    /// <summary>The organization being worked in, or empty until one is chosen.</summary>
    public int? OrganizationId { get; set; }

    /// <summary>The refresh token itself is never stored.</summary>
    public string RefreshTokenHash { get; set; } = "";

    public string? PreviousRefreshTokenHash { get; set; }

    public DateTimeOffset RefreshedAt { get; set; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset? RevokedAt { get; set; }
}
