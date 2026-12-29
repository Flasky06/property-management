using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public record UnitCategoryRequest : EditRequest
{
    public string? Name { get; init; }

    public LettingMode? LettingMode { get; init; }
}

public sealed record NewUnitCategoryRequest : UnitCategoryRequest
{
    /// <summary>Cannot be changed later, because it decides whether the units are residential or commercial.</summary>
    public Guid UnitKindId { get; init; }
}

public sealed record UnitCategoryResponse(
    Guid Id,
    Guid PropertyId,
    string Name,
    UnitKindResponse Kind,
    LettingMode LettingMode,
    bool IsActive,
    IReadOnlyList<AttributeValueResponse> Attributes) : EditableResponse;
