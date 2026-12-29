using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

public interface IPartyService
{
    Task<Result<PartyResponse>> RegisterIndividualAsync(NewIndividualRequest request, CancellationToken cancellationToken);

    Task<Result<PartyResponse>> RegisterCompanyAsync(NewCompanyRequest request, CancellationToken cancellationToken);

    Task<Result<PartyResponse>> UpdateIndividualAsync(Guid partyId, IndividualRequest request, CancellationToken cancellationToken);

    Task<Result<PartyResponse>> UpdateCompanyAsync(Guid partyId, CompanyRequest request, CancellationToken cancellationToken);

    Task<Result<PartyResponse>> GetAsync(Guid partyId, CancellationToken cancellationToken);

    Task<Page<PartySummary>> SearchAsync(PartySearch search, PageRequest page, CancellationToken cancellationToken);

    Task<Result<PartyResponse>> AddRoleAsync(Guid partyId, PartyRole role, CancellationToken cancellationToken);

    /// <summary>Takes a role away, unless it is in use. The party keeps a record that it had the role.</summary>
    Task<Result<PartyResponse>> VoidRoleAsync(Guid partyId, PartyRole role, string? reason, CancellationToken cancellationToken);

    Task<Result<PartyResponse>> ArchiveAsync(Guid partyId, CancellationToken cancellationToken);

    Task<Result<PartyResponse>> RestoreAsync(Guid partyId, CancellationToken cancellationToken);
}

public sealed class PartyService(
    IPartyRepository parties,
    IPropertyRepository properties,
    ILeaseRepository leases,
    ICurrentOrganization organization,
    Voiding voiding) : IPartyService
{
    internal static readonly Error NotFound = Error.NotFound("party.not_found", "This person or company was not found.");

    private static readonly Error Archived = Error.Conflict("party.archived", "This record is archived. Restore it before changing it.");

    private static readonly Error DuplicateIdentity = Error.Conflict(
        "party.duplicate_identity",
        "Someone with this ID or registration number is already recorded. Use that record, or confirm that this is someone else.");

    public Task<Result<PartyResponse>> RegisterIndividualAsync(NewIndividualRequest request, CancellationToken cancellationToken) =>
        RegisterAsync(new Individual { OrganizationId = organization.Id }, request.Roles, party => ApplyAsync(party, request, cancellationToken), cancellationToken);

    public Task<Result<PartyResponse>> RegisterCompanyAsync(NewCompanyRequest request, CancellationToken cancellationToken) =>
        RegisterAsync(new Company { OrganizationId = organization.Id }, request.Roles, party => ApplyAsync(party, request, cancellationToken), cancellationToken);

    public Task<Result<PartyResponse>> UpdateIndividualAsync(
        Guid partyId, IndividualRequest request, CancellationToken cancellationToken) =>
        ChangeAsync<Individual>(partyId, person => ApplyAsync(person, request, cancellationToken), cancellationToken, request.Version);

    public Task<Result<PartyResponse>> UpdateCompanyAsync(
        Guid partyId, CompanyRequest request, CancellationToken cancellationToken) =>
        ChangeAsync<Company>(partyId, company => ApplyAsync(company, request, cancellationToken), cancellationToken, request.Version);

    public async Task<Result<PartyResponse>> GetAsync(Guid partyId, CancellationToken cancellationToken) =>
        await parties.FindAsync(partyId, cancellationToken) is { } party ? PartyResponse.From(party) : NotFound;

    public async Task<Page<PartySummary>> SearchAsync(PartySearch search, PageRequest page, CancellationToken cancellationToken) =>
        (await parties.SearchAsync(search with { Text = ContactDetails.ToSearchText(search.Text) }, page, cancellationToken)).Map(PartySummary.From);

    public Task<Result<PartyResponse>> AddRoleAsync(Guid partyId, PartyRole role, CancellationToken cancellationToken) =>
        ChangeAsync<Party>(partyId, party => Task.FromResult(
            role == PartyRole.Tenant && MissingForTenant(party) is { Count: > 0 } missing
                ? Error.Conflict("party.tenant_details_needed", $"Before this can be a tenant, add: {string.Join(", ", missing)}.")
                : AddRoles(party, [role])), cancellationToken);

    public Task<Result<PartyResponse>> VoidRoleAsync(
        Guid partyId, PartyRole role, string? reason, CancellationToken cancellationToken) =>
        ChangeAsync<Party>(partyId, async party =>
        {
            if (!party.Roles.Contains(role))
            {
                return Error.NotFound("party.role_not_found", $"This party does not have the {role} role.");
            }

            var inUse = role == PartyRole.Owner
                ? await properties.IsActiveOwnerAsync(partyId, cancellationToken)
                : await leases.PartyHasOpenLeaseAsync(partyId, role, cancellationToken);
            if (inUse)
            {
                return Error.Conflict("party.role_in_use", $"The {role} role is in use by a current property or lease.");
            }

            var voided = voiding.Create(reason);
            if (!voided.IsSuccess)
            {
                return voided.Error;
            }

            party.Roles.Remove(role);
            party.VoidedRoles.Add(new VoidedRole(role, voided.Value));
            return null;
        }, cancellationToken);

    public Task<Result<PartyResponse>> ArchiveAsync(Guid partyId, CancellationToken cancellationToken) =>
        ChangeAsync<Party>(partyId, async party =>
        {
            if (await properties.IsActiveOwnerAsync(partyId, cancellationToken))
            {
                return Error.Conflict("party.owns_property", "This party still owns a property that is not archived.");
            }

            if (await leases.PartyHasOpenLeaseAsync(partyId, role: null, cancellationToken))
            {
                return Error.Conflict("party.has_open_lease", "This party is still named on an open lease.");
            }

            if (await parties.RepresentsACompanyAsync(partyId, organization.Today, cancellationToken))
            {
                return Error.Conflict("party.represents_company", "This person still has authority to act for a company. End it first.");
            }

            party.Status = RecordStatus.Archived;
            return null;
        }, cancellationToken);

    public async Task<Result<PartyResponse>> RestoreAsync(Guid partyId, CancellationToken cancellationToken)
    {
        if (await parties.FindAsync(partyId, cancellationToken) is not { } party)
        {
            return NotFound;
        }

        party.Status = RecordStatus.Active;
        await parties.SaveAsync(party, cancellationToken);
        return PartyResponse.From(party);
    }

    private async Task<Result<PartyResponse>> RegisterAsync<TParty>(
        TParty party, IReadOnlyCollection<PartyRole> roles, Func<TParty, Task<Error?>> apply, CancellationToken cancellationToken)
        where TParty : Party
    {
        if (AddRoles(party, roles) is { } roleError)
        {
            return roleError;
        }

        if (await apply(party) is { } error)
        {
            return error;
        }

        await parties.SaveAsync(party, cancellationToken);
        return PartyResponse.From(party);
    }

    private async Task<Result<PartyResponse>> ChangeAsync<TParty>(
        Guid partyId, Func<TParty, Task<Error?>> change, CancellationToken cancellationToken, int? version = null)
        where TParty : Party
    {
        if (await parties.FindAsync(partyId, cancellationToken) is not TParty party)
        {
            return NotFound;
        }

        if (party.Status == RecordStatus.Archived)
        {
            return Archived;
        }

        if (party.ChangedSince(version))
        {
            return Versions.Changed;
        }

        if (await change(party) is { } error)
        {
            return error;
        }

        await parties.SaveAsync(party, cancellationToken);
        return PartyResponse.From(party);
    }

    private static Error? AddRoles(Party party, IReadOnlyCollection<PartyRole> roles)
    {
        var check = new Validation();
        check.Check(roles.All(Enum.IsDefined), "Roles", "Choose one of the listed values.");
        if (check.Failed)
        {
            return check.ToError();
        }

        party.Roles.AddRange(roles.Except(party.Roles));
        return null;
    }

    private async Task<Error?> ApplyAsync(Individual person, IndividualRequest request, CancellationToken cancellationToken)
    {
        var check = new Validation();
        var name = check.PersonName(prefix: "", request.FirstName, request.MiddleName, request.LastName);
        var isTenant = person.Roles.Contains(PartyRole.Tenant);

        var nationality = (isTenant
            ? check.Required(nameof(request.NationalityCode), request.NationalityCode, 2)
            : check.Optional(nameof(request.NationalityCode), request.NationalityCode, 2))?.ToUpperInvariant();
        check.Check(
            string.IsNullOrEmpty(nationality) || Countries.Exists(nationality),
            nameof(request.NationalityCode), "Choose from the list of countries.");
        var gender = check.Choice(nameof(request.Gender), request.Gender, isTenant);
        check.Check(!isTenant || request.DateOfBirth is not null, nameof(request.DateOfBirth), "Enter a value.");
        check.Check(
            request.DateOfBirth is null || request.DateOfBirth <= organization.Today,
            nameof(request.DateOfBirth), "The date of birth cannot be in the future.");

        // A document type is no use without its number, or the other way round.
        var needsDocument = isTenant || request.IdDocumentType is not null || !string.IsNullOrWhiteSpace(request.IdDocumentNumber);
        var documentType = check.Choice(nameof(request.IdDocumentType), request.IdDocumentType, needsDocument);
        var documentNumber = needsDocument ? check.Required(nameof(request.IdDocumentNumber), request.IdDocumentNumber, 50) : null;
        check.Check(HasLetterOrDigit(documentNumber), nameof(request.IdDocumentNumber), "Use letters or digits.");
        var contact = ReadContact(person, request, check);
        if (check.Failed)
        {
            return check.ToError();
        }

        var identityKey = documentNumber is null ? null : $"ID:{documentType}:{Comparable(documentNumber)}";
        if (await IsUnconfirmedDuplicateAsync(person, identityKey, request, cancellationToken))
        {
            return DuplicateIdentity;
        }

        (person.FirstName, person.MiddleName, person.LastName) = name;
        person.DisplayName = PersonName.Join(name.First, name.Middle, name.Last);
        person.NationalityCode = nationality;
        person.Gender = gender;
        person.IdDocumentType = documentType;
        person.IdDocumentNumber = documentNumber;
        person.DateOfBirth = request.DateOfBirth;
        SetShared(person, contact, identityKey);
        return null;
    }

    private async Task<Error?> ApplyAsync(Company company, CompanyRequest request, CancellationToken cancellationToken)
    {
        var check = new Validation();
        var legalName = check.Required(nameof(request.LegalName), request.LegalName, 200);
        var registrationNumber = check.Optional(nameof(request.RegistrationNumber), request.RegistrationNumber, 50);
        check.Check(HasLetterOrDigit(registrationNumber), nameof(request.RegistrationNumber), "Use letters or digits.");
        var registeredAddress = check.Optional(nameof(request.RegisteredAddress), request.RegisteredAddress, 300);
        var natureOfBusiness = check.Optional(nameof(request.NatureOfBusiness), request.NatureOfBusiness, 200);
        var contact = ReadContact(company, request, check);
        if (check.Failed)
        {
            return check.ToError();
        }

        var identityKey = registrationNumber is null ? null : $"COMPANY:{Comparable(registrationNumber)}";
        if (await IsUnconfirmedDuplicateAsync(company, identityKey, request, cancellationToken))
        {
            return DuplicateIdentity;
        }

        company.LegalName = legalName;
        company.DisplayName = legalName;
        company.RegistrationNumber = registrationNumber;
        company.RegisteredAddress = registeredAddress;
        company.NatureOfBusiness = natureOfBusiness;
        SetShared(company, contact, identityKey);
        return null;
    }

    private async Task<bool> IsUnconfirmedDuplicateAsync(
        Party party, string? identityKey, PartyRequest request, CancellationToken cancellationToken) =>
        identityKey is not null
        && identityKey != party.IdentityKey
        && !request.AllowDuplicateIdentity
        && await parties.IdentityExistsAsync(identityKey, party.Id, cancellationToken);

    private static (string? Email, string? MobileNumber, string? TaxNumber) ReadContact(Party party, PartyRequest request, Validation check)
    {
        var isTenant = party.Roles.Contains(PartyRole.Tenant);
        return (
            ContactDetails.ReadEmail(check, nameof(request.Email), request.Email, isTenant),
            ContactDetails.ReadMobile(check, nameof(request.MobileNumber), request.MobileNumber, isTenant),
            check.Optional(nameof(request.TaxNumber), request.TaxNumber, 50));
    }

    private static void SetShared(Party party, (string? Email, string? MobileNumber, string? TaxNumber) contact, string? identityKey)
    {
        (party.Email, party.MobileNumber, party.TaxNumber) = contact;
        party.IdentityKey = identityKey;
    }

    /// <summary>What still has to be filled in before a party can be a tenant. Matches what registering a tenant requires.</summary>
    private static List<string> MissingForTenant(Party party)
    {
        List<(string Name, object? Value)> needed = [("email", party.Email), ("mobile number", party.MobileNumber)];
        if (party is Individual person)
        {
            needed.AddRange(
            [
                ("nationality", person.NationalityCode),
                ("gender", person.Gender),
                ("date of birth", person.DateOfBirth),
                ("identification type and number", person.IdDocumentNumber),
            ]);
        }

        return [.. needed.Where(detail => detail.Value is null).Select(detail => detail.Name)];
    }

    private static bool HasLetterOrDigit(string? value) => string.IsNullOrEmpty(value) || value.Any(char.IsLetterOrDigit);

    /// <summary>"12-345 a" and "12345A" are the same number written differently.</summary>
    private static string Comparable(string value) => string.Concat(value.Where(char.IsLetterOrDigit)).ToUpperInvariant();
}
