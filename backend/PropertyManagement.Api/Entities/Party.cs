namespace PropertyManagement.Entities;

/// <summary>Any person or company an organization deals with. A tenant is a party with the Tenant role.</summary>
public abstract class Party : OrganizationEntity
{
    public abstract PartyType PartyType { get; }

    [NotInTrail]
    public string DisplayName { get; set; } = "";

    public string? Email { get; set; }

    /// <summary>Always with the country code, such as +254712345678.</summary>
    public string? MobileNumber { get; set; }

    [HiddenInTrail]
    public string? TaxNumber { get; set; }

    /// <summary>The identity document or registration number in a comparable form, used to spot duplicates.</summary>
    [NotInTrail]
    public string? IdentityKey { get; set; }

    public RecordStatus Status { get; set; }

    public List<PartyRole> Roles { get; } = [];

    /// <summary>Roles they no longer have. The same role can be given and voided more than once.</summary>
    public List<VoidedRole> VoidedRoles { get; } = [];
}

public sealed record VoidedRole(PartyRole Role, Voided Voided);

public sealed class Individual : Party
{
    public override PartyType PartyType => PartyType.Individual;

    public string FirstName { get; set; } = "";

    public string? MiddleName { get; set; }

    public string LastName { get; set; } = "";

    /// <summary>Two letters, such as KE.</summary>
    public string? NationalityCode { get; set; }

    public Gender? Gender { get; set; }

    public IdDocumentType? IdDocumentType { get; set; }

    [HiddenInTrail]
    public string? IdDocumentNumber { get; set; }

    [HiddenInTrail]
    public DateOnly? DateOfBirth { get; set; }
}

public sealed class Company : Party
{
    public override PartyType PartyType => PartyType.Company;

    public string LegalName { get; set; } = "";

    public string? RegistrationNumber { get; set; }

    public string? RegisteredAddress { get; set; }

    public string? NatureOfBusiness { get; set; }

    public List<CompanyRepresentative> Representatives { get; } = [];
}
