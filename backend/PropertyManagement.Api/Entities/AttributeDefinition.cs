namespace PropertyManagement.Entities;

/// <summary>A detail the organization records about units, such as floor load or a balcony. Never affects money.</summary>
public sealed class AttributeDefinition : OrganizationEntity
{
    public required string Code { get; init; }

    public string Name { get; set; } = "";

    /// <summary>Fixed once created, because existing values would no longer fit.</summary>
    public required AttributeDataType DataType { get; init; }

    public string? UnitOfMeasure { get; set; }

    /// <summary>Limits the attribute to residential or commercial units, or empty for both.</summary>
    public UsageClass? UsageClass { get; init; }
}

/// <summary>One attribute's value. Only the field matching the definition's data type is set.</summary>
public sealed record AttributeValue(Guid AttributeDefinitionId, string? Text, decimal? Number, DateOnly? Date, bool? YesNo);
