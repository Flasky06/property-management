namespace PropertyManagement.Entities;

/// <summary>A client of the platform: a landlord, agency or property manager.</summary>
public sealed class Organization : IVersioned
{
    /// <summary>Given by the repository when the organization is added.</summary>
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public OrganizationType Type { get; set; }

    /// <summary>An IANA name such as Africa/Nairobi. Decides what "today" means.</summary>
    public string TimeZone { get; set; } = "";

    /// <summary>Used for a price that does not state its own.</summary>
    public string CurrencyCode { get; set; } = "";

    public bool IsActive { get; set; } = true;

    /// <inheritdoc/>
    [NotInTrail]
    public int Version { get; set; }
}
