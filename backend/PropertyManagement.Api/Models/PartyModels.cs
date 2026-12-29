using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public abstract record PartyRequest : EditRequest
{
    /// <summary>Required for tenants.</summary>
    public string? Email { get; init; }

    /// <summary>Required for tenants. Saved as +254712345678, however it is typed.</summary>
    public string? MobileNumber { get; init; }

    public string? TaxNumber { get; init; }

    /// <summary>Set this after a person has confirmed that a match on ID or registration number is someone else.</summary>
    public bool AllowDuplicateIdentity { get; init; }
}

/// <summary>A tenant needs everything here except a middle name.</summary>
public record IndividualRequest : PartyRequest
{
    public string? FirstName { get; init; }

    public string? MiddleName { get; init; }

    public string? LastName { get; init; }

    /// <summary>A two-letter code from the list of countries, such as KE.</summary>
    public string? NationalityCode { get; init; }

    public Gender? Gender { get; init; }

    public IdDocumentType? IdDocumentType { get; init; }

    public string? IdDocumentNumber { get; init; }

    public DateOnly? DateOfBirth { get; init; }
}

public record CompanyRequest : PartyRequest
{
    public string? LegalName { get; init; }

    public string? RegistrationNumber { get; init; }

    public string? RegisteredAddress { get; init; }

    public string? NatureOfBusiness { get; init; }
}

public sealed record NewIndividualRequest : IndividualRequest
{
    /// <summary>May be empty, for someone who only represents a company.</summary>
    public IReadOnlyList<PartyRole> Roles { get; init; } = [];
}

public sealed record NewCompanyRequest : CompanyRequest
{
    public IReadOnlyList<PartyRole> Roles { get; init; } = [];
}

public sealed record PartySearch(string? Text = null, PartyRole? Role = null, bool IncludeArchived = false);

/// <summary>For lists. Leaves out identity numbers.</summary>
public sealed record PartySummary(
    Guid Id, PartyType PartyType, string DisplayName, string? Email, string? MobileNumber, RecordStatus Status, IReadOnlyList<PartyRole> Roles)
{
    public static PartySummary From(Party party) =>
        new(party.Id, party.PartyType, party.DisplayName, party.Email, party.MobileNumber, party.Status, [.. party.Roles]);
}

/// <summary>One of <paramref name="Individual"/> and <paramref name="Company"/> is set, matching the type.</summary>
public sealed record PartyResponse(
    Guid Id,
    PartyType PartyType,
    string DisplayName,
    string? Email,
    string? MobileNumber,
    string? TaxNumber,
    RecordStatus Status,
    IReadOnlyList<PartyRole> Roles,
    IReadOnlyList<VoidedRoleResponse> VoidedRoles,
    IndividualDetails? Individual,
    CompanyDetails? Company) : EditableResponse
{
    public static PartyResponse From(Party party) => new(
        party.Id,
        party.PartyType,
        party.DisplayName,
        party.Email,
        party.MobileNumber,
        party.TaxNumber,
        party.Status,
        [.. party.Roles],
        [.. party.VoidedRoles.Select(voided => new VoidedRoleResponse(voided.Role, VoidedResponse.From(voided.Voided)!))],
        party is Individual person
            ? new(
                person.FirstName,
                person.MiddleName,
                person.LastName,
                person.NationalityCode,
                person.Gender,
                person.DateOfBirth,
                person.IdDocumentType,
                person.IdDocumentNumber)
            : null,
        party is Company company
            ? new(company.LegalName, company.RegistrationNumber, company.RegisteredAddress, company.NatureOfBusiness)
            : null)
    {
        Version = party.Version,
    };
}

public sealed record VoidedRoleResponse(PartyRole Role, VoidedResponse Voided);

public sealed record IndividualDetails(
    string FirstName,
    string? MiddleName,
    string LastName,
    string? NationalityCode,
    Gender? Gender,
    DateOnly? DateOfBirth,
    IdDocumentType? IdDocumentType,
    string? IdDocumentNumber);

public sealed record CompanyDetails(
    string LegalName, string? RegistrationNumber, string? RegisteredAddress, string? NatureOfBusiness);
