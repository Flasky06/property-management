using System.Text.RegularExpressions;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

public interface IPropertyService
{
    Task<Result<PropertyResponse>> CreateAsync(PropertyRequest request, CancellationToken cancellationToken);

    Task<Result<PropertyResponse>> UpdateAsync(Guid propertyId, PropertyRequest request, CancellationToken cancellationToken);

    Task<Result<PropertyResponse>> GetAsync(Guid propertyId, CancellationToken cancellationToken);

    Task<Page<PropertyResponse>> SearchAsync(PropertySearch search, PageRequest page, CancellationToken cancellationToken);

    Task<Result<PropertyResponse>> ArchiveAsync(Guid propertyId, CancellationToken cancellationToken);

    Task<Result<PropertyResponse>> RestoreAsync(Guid propertyId, CancellationToken cancellationToken);
}

public sealed partial class PropertyService(
    IPropertyRepository properties,
    IPartyRepository parties,
    ILeaseRepository leases,
    ICurrentOrganization organization) : IPropertyService
{
    internal static readonly Error NotFound = Error.NotFound("property.not_found", "This property was not found.");

    internal static readonly Error Archived = Error.Conflict("property.archived", "This property is archived. Restore it before changing it.");

    public Task<Result<PropertyResponse>> CreateAsync(PropertyRequest request, CancellationToken cancellationToken) =>
        ApplyAsync(new Property { OrganizationId = organization.Id }, request, cancellationToken);

    public async Task<Result<PropertyResponse>> UpdateAsync(Guid propertyId, PropertyRequest request, CancellationToken cancellationToken)
    {
        if (await properties.FindAsync(propertyId, cancellationToken) is not { } property)
        {
            return NotFound;
        }

        return property.Status == RecordStatus.Archived ? Archived
            : property.ChangedSince(request.Version) ? Versions.Changed
            : await ApplyAsync(property, request, cancellationToken);
    }

    public async Task<Result<PropertyResponse>> GetAsync(Guid propertyId, CancellationToken cancellationToken) =>
        await properties.FindAsync(propertyId, cancellationToken) is { } property ? PropertyResponse.From(property) : NotFound;

    public async Task<Page<PropertyResponse>> SearchAsync(PropertySearch search, PageRequest page, CancellationToken cancellationToken) =>
        (await properties.SearchAsync(search, page, cancellationToken)).Map(PropertyResponse.From);

    public async Task<Result<PropertyResponse>> ArchiveAsync(Guid propertyId, CancellationToken cancellationToken)
    {
        if (await properties.FindAsync(propertyId, cancellationToken) is not { } property)
        {
            return NotFound;
        }

        if (await leases.PropertyHasOpenLeaseAsync(propertyId, cancellationToken))
        {
            return Error.Conflict("property.has_open_lease", "This property still has an open lease.");
        }

        return await SetStatusAsync(property, RecordStatus.Archived, cancellationToken);
    }

    public async Task<Result<PropertyResponse>> RestoreAsync(Guid propertyId, CancellationToken cancellationToken)
    {
        if (await properties.FindAsync(propertyId, cancellationToken) is not { } property)
        {
            return NotFound;
        }

        if (!await IsValidOwnerAsync(property.OwnerPartyId, cancellationToken))
        {
            return Error.Conflict("property.owner_unavailable", "The owner is archived or no longer has the Owner role. Restore the owner first.");
        }

        return await SetStatusAsync(property, RecordStatus.Active, cancellationToken);
    }

    private async Task<Result<PropertyResponse>> ApplyAsync(Property property, PropertyRequest request, CancellationToken cancellationToken)
    {
        var check = new Validation();
        var code = check.Required(nameof(request.Code), request.Code, 20).ToUpperInvariant();
        check.Check(code.Length == 0 || CodePattern().IsMatch(code), nameof(request.Code), "Use letters, digits and hyphens.");
        var name = check.Required(nameof(request.Name), request.Name, 200);
        var propertyType = check.RequiredChoice(nameof(request.PropertyType), request.PropertyType);
        var addressLine = check.Required(nameof(request.AddressLine), request.AddressLine, 300);
        var city = check.Required(nameof(request.City), request.City, 100);
        var countryCode = check.Required(nameof(request.CountryCode), request.CountryCode, 2).ToUpperInvariant();
        check.Check(countryCode.Length == 0 || Countries.Exists(countryCode), nameof(request.CountryCode), "Choose from the list of countries.");
        check.Check(
            await IsValidOwnerAsync(request.OwnerPartyId, cancellationToken),
            nameof(request.OwnerPartyId), "Choose someone recorded as an owner and not archived.");
        if (check.Failed)
        {
            return check.ToError();
        }

        if (await properties.CodeExistsAsync(code, property.Id, cancellationToken))
        {
            return Error.Conflict("property.duplicate_code", $"Another property already uses the code {code}.");
        }

        property.Code = code;
        property.Name = name;
        property.PropertyType = propertyType;
        property.OwnerPartyId = request.OwnerPartyId;
        property.AddressLine = addressLine;
        property.City = city;
        property.CountryCode = countryCode;
        await properties.SaveAsync(property, cancellationToken);
        return PropertyResponse.From(property);
    }

    private async Task<bool> IsValidOwnerAsync(Guid? ownerPartyId, CancellationToken cancellationToken) =>
        ownerPartyId is null
        || (await parties.FindAsync(ownerPartyId.Value, cancellationToken) is { Status: RecordStatus.Active } owner
            && owner.Roles.Contains(PartyRole.Owner));

    private async Task<PropertyResponse> SetStatusAsync(Property property, RecordStatus status, CancellationToken cancellationToken)
    {
        property.Status = status;
        await properties.SaveAsync(property, cancellationToken);
        return PropertyResponse.From(property);
    }

    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9-]*\z")]
    private static partial Regex CodePattern();
}

internal static class PropertyChecks
{
    /// <summary>Returns why nothing in this property may be changed, or null if it may.</summary>
    public static async Task<Error?> FindLockAsync(
        this IPropertyRepository properties, Guid propertyId, CancellationToken cancellationToken) =>
        await properties.FindAsync(propertyId, cancellationToken) switch
        {
            null => PropertyService.NotFound,
            { Status: RecordStatus.Archived } => PropertyService.Archived,
            _ => null,
        };
}
