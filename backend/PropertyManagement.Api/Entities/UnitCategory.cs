namespace PropertyManagement.Entities;

/// <summary>A group of similar units in one property that share prices and attributes.</summary>
public sealed class UnitCategory : OrganizationEntity
{
    public required Guid PropertyId { get; init; }

    public required Guid UnitKindId { get; init; }

    public string Name { get; set; } = "";

    /// <summary>The starting value for new units. Changing it leaves existing units as they are.</summary>
    public LettingMode LettingMode { get; set; }

    public bool IsActive { get; set; } = true;

    public List<AttributeValue> Attributes { get; set; } = [];
}
