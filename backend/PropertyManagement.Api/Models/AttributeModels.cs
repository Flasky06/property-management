using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record AttributeDefinitionRequest
{
    public string? Code { get; init; }

    public string? Name { get; init; }

    public AttributeDataType? DataType { get; init; }

    public string? UnitOfMeasure { get; init; }

    public UsageClass? UsageClass { get; init; }
}

public sealed record RenameAttributeRequest(string? Name, string? UnitOfMeasure) : EditRequest;

public sealed record AttributeDefinitionResponse(
    Guid Id, string Code, string Name, AttributeDataType DataType, string? UnitOfMeasure, UsageClass? UsageClass)
    : EditableResponse
{
    public static AttributeDefinitionResponse From(AttributeDefinition definition) => new(
        definition.Id, definition.Code, definition.Name, definition.DataType, definition.UnitOfMeasure, definition.UsageClass)
    {
        Version = definition.Version,
    };
}

/// <summary>Every value the unit or category should have. One that is left out is removed.</summary>
public sealed record AttributeValuesRequest : EditRequest
{
    public required IReadOnlyList<AttributeValueRequest> Values { get; init; }
}

/// <summary>Set only the field that matches the attribute's data type.</summary>
public sealed record AttributeValueRequest(
    Guid AttributeDefinitionId, string? Text = null, decimal? Number = null, DateOnly? Date = null, bool? YesNo = null);

/// <param name="IsInherited">True when a unit takes this value from its category.</param>
public sealed record AttributeValueResponse(
    Guid AttributeDefinitionId,
    string Code,
    string Name,
    AttributeDataType DataType,
    string? UnitOfMeasure,
    string? Text,
    decimal? Number,
    DateOnly? Date,
    bool? YesNo,
    bool IsInherited)
{
    public static AttributeValueResponse From(AttributeDefinition definition, AttributeValue value, bool isInherited) => new(
        definition.Id, definition.Code, definition.Name, definition.DataType, definition.UnitOfMeasure,
        value.Text, value.Number, value.Date, value.YesNo, isInherited);
}
