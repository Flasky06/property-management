namespace PropertyManagement.Entities;

public sealed class Property : OrganizationEntity
{
    public string Code { get; set; } = "";

    public string Name { get; set; } = "";

    public PropertyType PropertyType { get; set; }

    /// <summary>The landlord, when an agency manages the property. Empty when the organization owns it.</summary>
    public Guid? OwnerPartyId { get; set; }

    public string AddressLine { get; set; } = "";

    public string City { get; set; } = "";

    public string CountryCode { get; set; } = "";

    public RecordStatus Status { get; set; }
}
