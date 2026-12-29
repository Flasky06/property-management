using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record UnitKindRequest
{
    public string? Code { get; init; }

    public string? Name { get; init; }

    public UsageClass? UsageClass { get; init; }
}

public sealed record RenameRequest(string? Name) : EditRequest;

public sealed record UnitKindResponse(Guid Id, string Code, string Name, UsageClass UsageClass, bool IsSystem) : EditableResponse
{
    public static UnitKindResponse From(UnitKind kind) =>
        new(kind.Id, kind.Code, kind.Name, kind.UsageClass, kind.IsSystem) { Version = kind.Version };
}
