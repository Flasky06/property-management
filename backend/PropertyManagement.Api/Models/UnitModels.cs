using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record UnitRequest : EditRequest
{
    public Guid UnitCategoryId { get; init; }

    /// <summary>The client's own name for the room, such as A1, Shop 3 or Mango House. Used once in a property.</summary>
    public string? UnitNumber { get; init; }

    public string? Block { get; init; }

    public string? Floor { get; init; }

    public decimal? AreaSqm { get; init; }

    public int? MaxOccupants { get; init; }

    /// <summary>If empty, a new unit takes its category's setting and an existing unit keeps its own.</summary>
    public LettingMode? LettingMode { get; init; }
}

public sealed record UnitSpaceRequest(string? Label);

public sealed record OperationalStatusRequest : EditRequest
{
    public required OperationalStatus Status { get; init; }
}

public sealed record UnitSearch(string? Text = null, Guid? UnitCategoryId = null, bool IncludeRetired = false);

/// <summary>For lists.</summary>
public sealed record UnitSummary(
    Guid Id, Guid UnitCategoryId, string UnitNumber, string? Block, string? Floor, LettingMode LettingMode, OperationalStatus OperationalStatus)
{
    public static UnitSummary From(Unit unit) => new(
        unit.Id, unit.UnitCategoryId, unit.UnitNumber, unit.Block, unit.Floor, unit.LettingMode, unit.OperationalStatus);
}

public sealed record UnitResponse(
    Guid Id,
    Guid PropertyId,
    Guid UnitCategoryId,
    string UnitNumber,
    string? Block,
    string? Floor,
    decimal? AreaSqm,
    int? MaxOccupants,
    UsageClass UsageClass,
    LettingMode LettingMode,
    OperationalStatus OperationalStatus,
    IReadOnlyList<UnitSpaceResponse> Spaces,
    IReadOnlyList<AttributeValueResponse> Attributes) : EditableResponse;

public sealed record UnitSpaceResponse(Guid Id, string Label, OperationalStatus OperationalStatus)
{
    public static UnitSpaceResponse From(UnitSpace space) => new(space.Id, space.Label, space.OperationalStatus);
}
