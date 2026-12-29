using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

public interface IUnitService
{
    Task<Result<UnitResponse>> CreateAsync(Guid propertyId, UnitRequest request, CancellationToken cancellationToken);

    Task<Result<UnitResponse>> UpdateAsync(Guid unitId, UnitRequest request, CancellationToken cancellationToken);

    Task<Result<UnitResponse>> SetStatusAsync(Guid unitId, OperationalStatus status, CancellationToken cancellationToken, int? version = null);

    /// <summary>Adds a bed, desk or similar to a unit that is let by space.</summary>
    Task<Result<UnitResponse>> AddSpaceAsync(Guid unitId, string? label, CancellationToken cancellationToken);

    Task<Result<UnitResponse>> SetSpaceStatusAsync(Guid unitId, Guid unitSpaceId, OperationalStatus status, CancellationToken cancellationToken, int? version = null);

    /// <summary>Replaces the unit's own attribute values. Anything left out falls back to the category's value.</summary>
    Task<Result<UnitResponse>> SetAttributesAsync(Guid unitId, IReadOnlyList<AttributeValueRequest> values, CancellationToken cancellationToken, int? version = null);

    Task<Result<UnitResponse>> GetAsync(Guid unitId, CancellationToken cancellationToken);

    Task<Result<Page<UnitSummary>>> SearchAsync(Guid propertyId, UnitSearch search, PageRequest page, CancellationToken cancellationToken);
}

public sealed class UnitService(
    IUnitRepository units,
    IUnitCategoryRepository categories,
    IPropertyRepository properties,
    IUnitKindRepository unitKinds,
    IAttributeDefinitionRepository definitions,
    ILeaseRepository leases,
    ICurrentOrganization organization) : IUnitService
{
    internal static readonly Error NotFound = Error.NotFound("unit.not_found", "This unit was not found.");

    private static readonly Error HasOpenLease = Error.Conflict("unit.has_open_lease", "This unit, or a space in it, still has an open lease.");

    public async Task<Result<UnitResponse>> CreateAsync(Guid propertyId, UnitRequest request, CancellationToken cancellationToken)
    {
        if (await properties.FindLockAsync(propertyId, cancellationToken) is { } locked)
        {
            return locked;
        }

        var category = await categories.FindAsync(request.UnitCategoryId, cancellationToken);
        var unit = new Unit
        {
            OrganizationId = organization.Id,
            PropertyId = propertyId,
            LettingMode = category?.LettingMode ?? LettingMode.WholeUnit,
        };
        return await ApplyAsync(unit, category, request, cancellationToken);
    }

    public Task<Result<UnitResponse>> UpdateAsync(Guid unitId, UnitRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(unitId, async unit =>
        {
            var category = await categories.FindAsync(request.UnitCategoryId, cancellationToken);

            if (request.LettingMode is { } lettingMode && lettingMode != unit.LettingMode)
            {
                if (await leases.UnitHasOpenLeaseAsync(unitId, cancellationToken))
                {
                    return HasOpenLease;
                }

                if (unit.Spaces.Exists(space => space.OperationalStatus != OperationalStatus.Retired))
                {
                    return Error.Conflict("unit.has_spaces", "Retire the spaces in this unit before letting it as a whole.");
                }
            }

            if (category is not null && category.Id != unit.UnitCategoryId
                && await FindMisfitAsync(unit, category, cancellationToken) is { } misfit)
            {
                return Error.Conflict(
                    "unit.attribute_does_not_fit",
                    $"This unit has a value for {misfit.Name}, which is only for {misfit.UsageClass} units. Remove it first.");
            }

            return await ApplyAsync(unit, category, request, cancellationToken);
        }, cancellationToken, request.Version);

    public Task<Result<UnitResponse>> SetStatusAsync(Guid unitId, OperationalStatus status, CancellationToken cancellationToken, int? version = null) =>
        ChangeAsync(unitId, async unit =>
        {
            if (ReadStatus(status) is { } invalid)
            {
                return invalid;
            }

            // A leased unit can be out of service, for example during repairs, but it cannot be retired.
            if (status == OperationalStatus.Retired && await leases.UnitHasOpenLeaseAsync(unitId, cancellationToken))
            {
                return HasOpenLease;
            }

            unit.OperationalStatus = status;
            return await SaveAsync(unit, cancellationToken);
        }, cancellationToken, version);

    public Task<Result<UnitResponse>> AddSpaceAsync(Guid unitId, string? label, CancellationToken cancellationToken) =>
        ChangeAsync(unitId, async unit =>
        {
            var check = new Validation();
            var text = check.Required("Label", label, 50);
            if (check.Failed)
            {
                return check.ToError();
            }

            if (unit.LettingMode != LettingMode.BySpace)
            {
                return Error.Conflict("unit.not_let_by_space", "This unit is let as a whole. Change it to be let by space first.");
            }

            if (unit.OperationalStatus == OperationalStatus.Retired)
            {
                return Error.Conflict("unit.retired", "This unit is retired.");
            }

            if (unit.Spaces.Exists(space => string.Equals(space.Label, text, StringComparison.OrdinalIgnoreCase)))
            {
                return Error.Conflict("unit_space.duplicate_label", $"This unit already has a space called {text}.");
            }

            unit.Spaces.Add(new UnitSpace { OrganizationId = organization.Id, Label = text });
            return await SaveAsync(unit, cancellationToken);
        }, cancellationToken);

    public Task<Result<UnitResponse>> SetSpaceStatusAsync(
        Guid unitId, Guid unitSpaceId, OperationalStatus status, CancellationToken cancellationToken, int? version = null) =>
        ChangeAsync(unitId, async unit =>
        {
            if (unit.Spaces.Find(candidate => candidate.Id == unitSpaceId) is not { } space)
            {
                return Error.NotFound("unit_space.not_found", "This space was not found.");
            }

            if (ReadStatus(status) is { } invalid)
            {
                return invalid;
            }

            if (status != OperationalStatus.Retired && unit.LettingMode != LettingMode.BySpace)
            {
                return Error.Conflict("unit.not_let_by_space", "This unit is let as a whole. Change it to be let by space first.");
            }

            if (status == OperationalStatus.Retired && await leases.SpaceHasOpenLeaseAsync(unitSpaceId, cancellationToken))
            {
                return Error.Conflict("unit_space.has_open_lease", "This space still has an open lease.");
            }

            space.OperationalStatus = status;
            return await SaveAsync(unit, cancellationToken);
        }, cancellationToken, version);

    public Task<Result<UnitResponse>> SetAttributesAsync(
        Guid unitId, IReadOnlyList<AttributeValueRequest> values, CancellationToken cancellationToken, int? version = null) =>
        ChangeAsync(unitId, async unit =>
        {
            var category = await categories.FindAsync(unit.UnitCategoryId, cancellationToken);
            var kind = await unitKinds.FindAsync(category!.UnitKindId, cancellationToken);
            var read = AttributeValues.Read(values, await definitions.ListAsync(cancellationToken), kind!.UsageClass);
            if (!read.IsSuccess)
            {
                return read.Error;
            }

            unit.Attributes = read.Value;
            return await SaveAsync(unit, cancellationToken);
        }, cancellationToken, version);

    public async Task<Result<UnitResponse>> GetAsync(Guid unitId, CancellationToken cancellationToken) =>
        await units.FindAsync(unitId, cancellationToken) is { } unit ? await ToResponseAsync(unit, cancellationToken) : NotFound;

    public async Task<Result<Page<UnitSummary>>> SearchAsync(
        Guid propertyId, UnitSearch search, PageRequest page, CancellationToken cancellationToken) =>
        await properties.FindAsync(propertyId, cancellationToken) is null
            ? PropertyService.NotFound
            : (await units.SearchAsync(propertyId, search, page, cancellationToken)).Map(UnitSummary.From);

    private async Task<Result<UnitResponse>> ApplyAsync(
        Unit unit, UnitCategory? category, UnitRequest request, CancellationToken cancellationToken)
    {
        var isSameCategory = category is not null && category.Id == unit.UnitCategoryId;

        var check = new Validation();
        check.Check(
            category is not null && category.PropertyId == unit.PropertyId,
            nameof(request.UnitCategoryId), "Choose a category from this property.");
        check.Check(
            category is null || category.IsActive || isSameCategory,
            nameof(request.UnitCategoryId), "This category is not taking new units.");
        var unitNumber = check.Required(nameof(request.UnitNumber), request.UnitNumber, 100);
        var block = check.Optional(nameof(request.Block), request.Block, 50);
        var floor = check.Optional(nameof(request.Floor), request.Floor, 20);
        check.Check(request.AreaSqm is null or (> 0 and < 10_000_000), nameof(request.AreaSqm), "Enter an area above zero.");
        check.Check(request.MaxOccupants is null or > 0, nameof(request.MaxOccupants), "Enter a number above zero.");
        if (request.LettingMode is not null)
        {
            check.RequiredChoice(nameof(request.LettingMode), request.LettingMode);
        }

        if (check.Failed)
        {
            return check.ToError();
        }

        if (await units.NumberExistsAsync(unit.PropertyId, unitNumber, unit.Id, cancellationToken))
        {
            return Error.Conflict("unit.duplicate_number", $"This property already has a unit numbered {unitNumber}.");
        }

        unit.UnitCategoryId = category!.Id;
        unit.UnitNumber = unitNumber;
        unit.Block = block;
        unit.Floor = floor;
        unit.AreaSqm = request.AreaSqm;
        unit.MaxOccupants = request.MaxOccupants;
        unit.LettingMode = request.LettingMode ?? unit.LettingMode;
        return await SaveAsync(unit, cancellationToken);
    }

    private async Task<Result<UnitResponse>> ChangeAsync(
        Guid unitId, Func<Unit, Task<Result<UnitResponse>>> change, CancellationToken cancellationToken, int? version = null)
    {
        if (await units.FindAsync(unitId, cancellationToken) is not { } unit)
        {
            return NotFound;
        }

        return await properties.FindLockAsync(unit.PropertyId, cancellationToken) is { } locked ? locked
            : unit.ChangedSince(version) ? Versions.Changed
            : await change(unit);
    }

    private async Task<AttributeDefinition?> FindMisfitAsync(Unit unit, UnitCategory newCategory, CancellationToken cancellationToken)
    {
        var kind = await unitKinds.FindAsync(newCategory.UnitKindId, cancellationToken);
        return (await definitions.ListAsync(cancellationToken)).FirstOrDefault(definition =>
            !AttributeValues.Fits(definition, kind!.UsageClass)
            && unit.Attributes.Exists(value => value.AttributeDefinitionId == definition.Id));
    }

    private static Error? ReadStatus(OperationalStatus status)
    {
        var check = new Validation();
        check.RequiredChoice<OperationalStatus>("OperationalStatus", status);
        return check.Failed ? check.ToError() : null;
    }

    private async Task<UnitResponse> SaveAsync(Unit unit, CancellationToken cancellationToken)
    {
        await units.SaveAsync(unit, cancellationToken);
        return await ToResponseAsync(unit, cancellationToken);
    }

    private async Task<UnitResponse> ToResponseAsync(Unit unit, CancellationToken cancellationToken)
    {
        var category = await categories.FindAsync(unit.UnitCategoryId, cancellationToken);
        var kind = await unitKinds.FindAsync(category!.UnitKindId, cancellationToken);
        var allDefinitions = await definitions.ListAsync(cancellationToken);

        var inherited = category.Attributes.ExceptBy(
            unit.Attributes.Select(value => value.AttributeDefinitionId), value => value.AttributeDefinitionId);
        var attributes = AttributeValues.Describe(unit.Attributes, allDefinitions, isInherited: false)
            .Concat(AttributeValues.Describe(inherited, allDefinitions, isInherited: true));

        return new UnitResponse(
            unit.Id,
            unit.PropertyId,
            unit.UnitCategoryId,
            unit.UnitNumber,
            unit.Block,
            unit.Floor,
            unit.AreaSqm,
            unit.MaxOccupants,
            kind!.UsageClass,
            unit.LettingMode,
            unit.OperationalStatus,
            [.. unit.Spaces.OrderBy(space => space.Label).Select(UnitSpaceResponse.From)],
            [.. attributes.OrderBy(value => value.Name)])
        {
            Version = unit.Version,
        };
    }
}
