using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

public interface IUnitCategoryService
{
    Task<Result<UnitCategoryResponse>> CreateAsync(Guid propertyId, NewUnitCategoryRequest request, CancellationToken cancellationToken);

    Task<Result<UnitCategoryResponse>> UpdateAsync(Guid unitCategoryId, UnitCategoryRequest request, CancellationToken cancellationToken);

    /// <summary>An inactive category keeps its units but takes no new ones.</summary>
    Task<Result<UnitCategoryResponse>> SetActiveAsync(Guid unitCategoryId, bool isActive, CancellationToken cancellationToken);

    /// <summary>Replaces all of the category's attribute values.</summary>
    Task<Result<UnitCategoryResponse>> SetAttributesAsync(
        Guid unitCategoryId, IReadOnlyList<AttributeValueRequest> values, CancellationToken cancellationToken, int? version = null);

    Task<Result<UnitCategoryResponse>> GetAsync(Guid unitCategoryId, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<UnitCategoryResponse>>> ListAsync(Guid propertyId, CancellationToken cancellationToken);
}

public sealed class UnitCategoryService(
    IUnitCategoryRepository categories,
    IPropertyRepository properties,
    IUnitKindRepository unitKinds,
    IAttributeDefinitionRepository definitions,
    ICurrentOrganization organization) : IUnitCategoryService
{
    internal static readonly Error NotFound = Error.NotFound("unit_category.not_found", "This unit category was not found.");

    public async Task<Result<UnitCategoryResponse>> CreateAsync(
        Guid propertyId, NewUnitCategoryRequest request, CancellationToken cancellationToken)
    {
        if (await properties.FindLockAsync(propertyId, cancellationToken) is { } locked)
        {
            return locked;
        }

        // The kind is not compared with the property's type: a residential building may still have a shop.
        var kind = await unitKinds.FindAsync(request.UnitKindId, cancellationToken);
        var category = new UnitCategory { OrganizationId = organization.Id, PropertyId = propertyId, UnitKindId = request.UnitKindId };
        return await ApplyAsync(category, request, kindExists: kind is not null, cancellationToken);
    }

    public Task<Result<UnitCategoryResponse>> UpdateAsync(
        Guid unitCategoryId, UnitCategoryRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(unitCategoryId, category => ApplyAsync(category, request, kindExists: true, cancellationToken), cancellationToken, request.Version);

    public Task<Result<UnitCategoryResponse>> SetActiveAsync(Guid unitCategoryId, bool isActive, CancellationToken cancellationToken) =>
        ChangeAsync(unitCategoryId, async category =>
        {
            category.IsActive = isActive;
            return await SaveAsync(category, cancellationToken);
        }, cancellationToken);

    public Task<Result<UnitCategoryResponse>> SetAttributesAsync(
        Guid unitCategoryId, IReadOnlyList<AttributeValueRequest> values, CancellationToken cancellationToken, int? version = null) =>
        ChangeAsync(unitCategoryId, async category =>
        {
            var kind = await unitKinds.FindAsync(category.UnitKindId, cancellationToken);
            var read = AttributeValues.Read(values, await definitions.ListAsync(cancellationToken), kind!.UsageClass);
            if (!read.IsSuccess)
            {
                return read.Error;
            }

            category.Attributes = read.Value;
            return await SaveAsync(category, cancellationToken);
        }, cancellationToken, version);

    public async Task<Result<UnitCategoryResponse>> GetAsync(Guid unitCategoryId, CancellationToken cancellationToken) =>
        await categories.FindAsync(unitCategoryId, cancellationToken) is { } category
            ? (await ToResponsesAsync([category], cancellationToken))[0]
            : NotFound;

    public async Task<Result<IReadOnlyList<UnitCategoryResponse>>> ListAsync(Guid propertyId, CancellationToken cancellationToken)
    {
        if (await properties.FindAsync(propertyId, cancellationToken) is null)
        {
            return PropertyService.NotFound;
        }

        var found = await categories.ListAsync(propertyId, cancellationToken);
        return await ToResponsesAsync([.. found.OrderBy(category => category.Name)], cancellationToken);
    }

    private async Task<Result<UnitCategoryResponse>> ApplyAsync(
        UnitCategory category, UnitCategoryRequest request, bool kindExists, CancellationToken cancellationToken)
    {
        var check = new Validation();
        var name = check.Required(nameof(request.Name), request.Name, 100);
        var lettingMode = check.RequiredChoice(nameof(request.LettingMode), request.LettingMode);
        check.Check(kindExists, nameof(NewUnitCategoryRequest.UnitKindId), "Choose one of the organization's unit kinds.");
        if (check.Failed)
        {
            return check.ToError();
        }

        if (await categories.NameExistsAsync(category.PropertyId, name, category.Id, cancellationToken))
        {
            return Error.Conflict("unit_category.duplicate_name", $"This property already has a category called {name}.");
        }

        category.Name = name;
        category.LettingMode = lettingMode;
        return await SaveAsync(category, cancellationToken);
    }

    private async Task<Result<UnitCategoryResponse>> ChangeAsync(
        Guid unitCategoryId, Func<UnitCategory, Task<Result<UnitCategoryResponse>>> change, CancellationToken cancellationToken, int? version = null)
    {
        if (await categories.FindAsync(unitCategoryId, cancellationToken) is not { } category)
        {
            return NotFound;
        }

        return await properties.FindLockAsync(category.PropertyId, cancellationToken) is { } locked ? locked
            : category.ChangedSince(version) ? Versions.Changed
            : await change(category);
    }

    private async Task<UnitCategoryResponse> SaveAsync(UnitCategory category, CancellationToken cancellationToken)
    {
        await categories.SaveAsync(category, cancellationToken);
        return (await ToResponsesAsync([category], cancellationToken))[0];
    }

    private async Task<UnitCategoryResponse[]> ToResponsesAsync(
        IReadOnlyList<UnitCategory> found, CancellationToken cancellationToken)
    {
        var kinds = (await unitKinds.ListAsync(cancellationToken)).ToDictionary(kind => kind.Id);
        var allDefinitions = await definitions.ListAsync(cancellationToken);

        return [.. found.Select(category => new UnitCategoryResponse(
            category.Id,
            category.PropertyId,
            category.Name,
            UnitKindResponse.From(kinds[category.UnitKindId]),
            category.LettingMode,
            category.IsActive,
            [.. AttributeValues.Describe(category.Attributes, allDefinitions, isInherited: false).OrderBy(value => value.Name)])
        {
            Version = category.Version,
        })];
    }
}
