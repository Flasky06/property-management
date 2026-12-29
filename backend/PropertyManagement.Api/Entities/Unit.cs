namespace PropertyManagement.Entities;

/// <summary>
/// Something that can be let. Whether it is vacant is not stored here, because leases decide that.
/// </summary>
public sealed class Unit : OrganizationEntity
{
    public required Guid PropertyId { get; init; }

    public Guid UnitCategoryId { get; set; }

    public string UnitNumber { get; set; } = "";

    public string? Block { get; set; }

    public string? Floor { get; set; }

    public decimal? AreaSqm { get; set; }

    public int? MaxOccupants { get; set; }

    public LettingMode LettingMode { get; set; }

    public OperationalStatus OperationalStatus { get; set; }

    public List<UnitSpace> Spaces { get; } = [];

    /// <summary>Values that differ from the category's, or that the category does not have.</summary>
    public List<AttributeValue> Attributes { get; set; } = [];
}

/// <summary>A bed, desk or similar that is let on its own.</summary>
public sealed class UnitSpace : OrganizationEntity
{
    public required string Label { get; init; }

    public OperationalStatus OperationalStatus { get; set; }
}
