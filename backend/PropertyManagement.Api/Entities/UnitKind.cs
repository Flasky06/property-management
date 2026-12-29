namespace PropertyManagement.Entities;

/// <summary>What a unit is: bedsitter, shop, warehouse and so on. Each organization can add its own.</summary>
public sealed class UnitKind : OrganizationEntity
{
    public required string Code { get; init; }

    public string Name { get; set; } = "";

    /// <summary>Fixed once created, because changing it would reclassify existing units.</summary>
    public required UsageClass UsageClass { get; init; }

    public bool IsSystem { get; init; }
}
