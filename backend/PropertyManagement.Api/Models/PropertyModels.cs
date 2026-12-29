using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record PropertyRequest : EditRequest
{
    public string? Code { get; init; }

    public string? Name { get; init; }

    public PropertyType? PropertyType { get; init; }

    public Guid? OwnerPartyId { get; init; }

    public string? AddressLine { get; init; }

    public string? City { get; init; }

    public string? CountryCode { get; init; }
}

public sealed record PropertySearch(string? Text = null, bool IncludeArchived = false);

public sealed record PropertyResponse(
    Guid Id,
    string Code,
    string Name,
    PropertyType PropertyType,
    Guid? OwnerPartyId,
    string AddressLine,
    string City,
    string CountryCode,
    RecordStatus Status) : EditableResponse
{
    public static PropertyResponse From(Property property) => new(
        property.Id,
        property.Code,
        property.Name,
        property.PropertyType,
        property.OwnerPartyId,
        property.AddressLine,
        property.City,
        property.CountryCode,
        property.Status)
    {
        Version = property.Version,
    };
}
