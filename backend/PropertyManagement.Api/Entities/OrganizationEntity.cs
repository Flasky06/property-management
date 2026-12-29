namespace PropertyManagement.Entities;

/// <summary>A record that belongs to one organization and must never be seen by another.</summary>
public abstract class OrganizationEntity : IVersioned
{
    public required int OrganizationId { get; init; }

    public Guid Id { get; init; } = EntityId.New();

    /// <inheritdoc/>
    [NotInTrail]
    public int Version { get; set; }
}
