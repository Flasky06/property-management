using System.Text.RegularExpressions;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

public interface IUnitKindService
{
    Task<Result<UnitKindResponse>> CreateAsync(UnitKindRequest request, CancellationToken cancellationToken);

    Task<Result<UnitKindResponse>> RenameAsync(Guid unitKindId, string? name, CancellationToken cancellationToken, int? version = null);

    Task<IReadOnlyList<UnitKindResponse>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Gives the organization the standard kinds it does not have yet. Safe to run again.</summary>
    Task AddMissingDefaultsAsync(CancellationToken cancellationToken);
}

public sealed partial class UnitKindService(
    IUnitKindRepository unitKinds,
    ICurrentOrganization organization) : IUnitKindService
{
    private static readonly (string Code, string Name, UsageClass UsageClass)[] Defaults =
    [
        ("APARTMENT", "Apartment", UsageClass.Residential),
        ("BEDSITTER", "Bedsitter", UsageClass.Residential),
        ("SINGLE_ROOM", "Single room", UsageClass.Residential),
        ("RENTAL_HOUSE", "Rental house", UsageClass.Residential),
        ("HOSTEL_ROOM", "Hostel room", UsageClass.Residential),
        ("SHARED_ROOM", "Shared room", UsageClass.Residential),
        ("SHOP", "Retail shop", UsageClass.Commercial),
        ("OFFICE", "Office", UsageClass.Commercial),
        ("WAREHOUSE", "Warehouse", UsageClass.Commercial),
        ("INDUSTRIAL", "Industrial premises", UsageClass.Commercial),
        ("COMMERCIAL_UNIT", "Commercial unit", UsageClass.Commercial),
    ];

    public async Task<Result<UnitKindResponse>> CreateAsync(UnitKindRequest request, CancellationToken cancellationToken)
    {
        var check = new Validation();
        var code = check.Required(nameof(request.Code), request.Code, 50).ToUpperInvariant();
        check.Check(code.Length == 0 || CodePattern().IsMatch(code), nameof(request.Code), "Use letters, digits and underscores.");
        var name = check.Required(nameof(request.Name), request.Name, 100);
        var usageClass = check.RequiredChoice(nameof(request.UsageClass), request.UsageClass);
        if (check.Failed)
        {
            return check.ToError();
        }

        if ((await unitKinds.ListAsync(cancellationToken)).Any(kind => kind.Code == code))
        {
            return Error.Conflict("unit_kind.duplicate_code", $"Another unit kind already uses the code {code}.");
        }

        var kind = new UnitKind { OrganizationId = organization.Id, Code = code, Name = name, UsageClass = usageClass };
        await unitKinds.SaveAsync(kind, cancellationToken);
        return UnitKindResponse.From(kind);
    }

    public async Task<Result<UnitKindResponse>> RenameAsync(Guid unitKindId, string? name, CancellationToken cancellationToken, int? version = null)
    {
        if (await unitKinds.FindAsync(unitKindId, cancellationToken) is not { } kind)
        {
            return Error.NotFound("unit_kind.not_found", "This unit kind was not found.");
        }

        if (kind.ChangedSince(version))
        {
            return Versions.Changed;
        }

        var check = new Validation();
        var newName = check.Required("Name", name, 100);
        if (check.Failed)
        {
            return check.ToError();
        }

        kind.Name = newName;
        await unitKinds.SaveAsync(kind, cancellationToken);
        return UnitKindResponse.From(kind);
    }

    public async Task<IReadOnlyList<UnitKindResponse>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await unitKinds.ListAsync(cancellationToken))
            .OrderBy(kind => kind.UsageClass)
            .ThenBy(kind => kind.Name)
            .Select(UnitKindResponse.From)];

    public async Task AddMissingDefaultsAsync(CancellationToken cancellationToken)
    {
        var existing = (await unitKinds.ListAsync(cancellationToken)).Select(kind => kind.Code).ToHashSet();

        foreach (var (code, name, usageClass) in Defaults.Where(kind => !existing.Contains(kind.Code)))
        {
            await unitKinds.SaveAsync(
                new UnitKind { OrganizationId = organization.Id, Code = code, Name = name, UsageClass = usageClass, IsSystem = true },
                cancellationToken);
        }
    }

    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9_]*\z")]
    private static partial Regex CodePattern();
}
