using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Tests;

public sealed class PartyServiceTests
{
    private readonly TestWorld _world = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Registering_a_person_tidies_and_saves_the_details()
    {
        var registered = await _world.Parties.RegisterIndividualAsync(
            TestWorld.PersonRequest() with { FirstName = " Test ", MiddleName = "Middle", MobileNumber = "0700 000-003", Roles = [PartyRole.Tenant, PartyRole.Tenant] },
            Cancellation);

        var saved = (await _world.Parties.GetAsync(registered.Value.Id, Cancellation)).Value;
        Assert.Equal("Test Middle Person", saved.DisplayName);
        Assert.Equal("+254700000003", saved.MobileNumber);
        Assert.Equal([PartyRole.Tenant], saved.Roles);
        Assert.Equal(("KE", Gender.Female, IdDocumentType.NationalId), (saved.Individual?.NationalityCode, saved.Individual?.Gender, saved.Individual?.IdDocumentType));
        Assert.Null(saved.Company);
    }

    [Fact]
    public async Task Every_problem_is_reported_at_once()
    {
        var result = await _world.Parties.RegisterIndividualAsync(
            new NewIndividualRequest { FirstName = " ", Email = "not-an-email", MobileNumber = "12", NationalityCode = "ZZ", Gender = (Gender)9, IdDocumentType = IdDocumentType.Passport, DateOfBirth = TestWorld.Today.AddDays(1) },
            Cancellation);

        Expect.Invalid(result, "FirstName", "LastName", "Email", "MobileNumber", "NationalityCode", "Gender", "IdDocumentNumber", "DateOfBirth");
    }

    [Theory]
    [InlineData("0712 345 678", "+254712345678")]
    [InlineData("712345678", "+254712345678")]
    [InlineData("254712345678", "+254712345678")]
    [InlineData("+254 (0) 712-345-678", "+254712345678")]
    [InlineData("0110 000 000", "+254110000000")]
    [InlineData("+256 772 000 000", "+256772000000")]
    [InlineData("+1 202 555 0100", "+12025550100")]
    [InlineData("0712 345 67", null)]
    [InlineData("+254 712 345 6789", null)]
    [InlineData("020 000 0000", null)]
    [InlineData("256772000000", null)]
    [InlineData("call me", null)]
    public async Task Mobile_numbers_are_saved_with_their_country_code(string typed, string? saved)
    {
        var result = await _world.Parties.RegisterIndividualAsync(new NewIndividualRequest { FirstName = "Test", LastName = "Person", MobileNumber = typed }, Cancellation);

        if (saved is null)
        {
            Expect.Invalid(result, "MobileNumber");
        }
        else
        {
            Assert.Equal(saved, result.Value.MobileNumber);
        }
    }

    [Fact]
    public async Task Tenants_need_all_their_details_and_companies_need_contacts()
    {
        Expect.Invalid(
            await _world.Parties.RegisterIndividualAsync(new NewIndividualRequest { FirstName = "Test", LastName = "Person", Roles = [PartyRole.Tenant] }, Cancellation),
            "Email", "MobileNumber", "NationalityCode", "Gender", "DateOfBirth", "IdDocumentType", "IdDocumentNumber");
        Expect.Invalid(
            await _world.Parties.RegisterCompanyAsync(new NewCompanyRequest { LegalName = "Test Ltd", Roles = [PartyRole.Tenant] }, Cancellation),
            "Email", "MobileNumber");

        // Nobody can become or stay a tenant without them either.
        var owner = (await _world.Parties.RegisterIndividualAsync(new NewIndividualRequest { FirstName = "Test", LastName = "Person", Roles = [PartyRole.Owner] }, Cancellation)).Value;
        var refused = await _world.Parties.AddRoleAsync(owner.Id, PartyRole.Tenant, Cancellation);
        Expect.Fails(refused, "party.tenant_details_needed");
        Assert.All(["email", "mobile", "nationality", "gender", "birth", "identification"], detail => Assert.Contains(detail, refused.Error!.Message));
        var tenant = await _world.AddPersonAsync("Tenant", PartyRole.Tenant);
        Expect.Invalid(
            await _world.Parties.UpdateIndividualAsync(tenant.Id, new IndividualRequest { FirstName = "Test", LastName = "Tenant", Email = "a@example.test", MobileNumber = "0700000003" }, Cancellation),
            "NationalityCode", "Gender", "DateOfBirth", "IdDocumentType", "IdDocumentNumber");
    }

    [Theory]
    [InlineData("0700 000 003")]
    [InlineData("0700")]
    [InlineData("+254 700")]
    [InlineData("test p")]
    public async Task People_are_found_by_name_or_by_mobile_as_it_is_usually_typed(string text)
    {
        await _world.AddPersonAsync();
        await _world.AddCompanyAsync("Other Ltd");
        var expected = text.EndsWith("003") || text.StartsWith("test") ? 1 : 2;

        Assert.Equal(expected, (await _world.Parties.SearchAsync(new PartySearch(text), new PageRequest(1, 10), Cancellation)).TotalCount);
    }

    [Fact]
    public async Task The_same_ID_written_differently_is_a_duplicate_until_confirmed()
    {
        var request = new NewIndividualRequest { FirstName = "Test", LastName = "One", IdDocumentType = IdDocumentType.NationalId, IdDocumentNumber = "12-345 a" };
        Assert.True((await _world.Parties.RegisterIndividualAsync(request, Cancellation)).IsSuccess);

        var again = request with { LastName = "Two", IdDocumentNumber = "12345A" };
        Expect.Fails(await _world.Parties.RegisterIndividualAsync(again, Cancellation), "party.duplicate_identity");
        Assert.True((await _world.Parties.RegisterIndividualAsync(again with { AllowDuplicateIdentity = true }, Cancellation)).IsSuccess);
        Assert.True((await _world.Parties.RegisterIndividualAsync(again with { IdDocumentType = IdDocumentType.Passport }, Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task Saving_someone_again_does_not_make_them_their_own_duplicate()
    {
        var request = new NewCompanyRequest { LegalName = "Test Ltd", RegistrationNumber = "CPR/1" };
        var company = (await _world.Parties.RegisterCompanyAsync(request, Cancellation)).Value;

        var updated = await _world.Parties.UpdateCompanyAsync(
            company.Id, new CompanyRequest { LegalName = "Renamed Ltd", RegistrationNumber = "CPR/1" }, Cancellation);

        Assert.Equal("Renamed Ltd", updated.Value.DisplayName);
    }

    [Fact]
    public async Task A_failed_update_changes_nothing()
    {
        var person = await _world.AddPersonAsync("Before");

        Expect.Invalid(await _world.Parties.UpdateIndividualAsync(
            person.Id, new IndividualRequest { FirstName = "Test", LastName = "After", Email = "wrong" }, Cancellation), "Email");

        Assert.Equal("Test Before", (await _world.Parties.GetAsync(person.Id, Cancellation)).Value.DisplayName);
    }

    [Fact]
    public async Task A_person_cannot_be_updated_as_a_company()
    {
        var person = await _world.AddPersonAsync();

        Expect.Fails(await _world.Parties.UpdateCompanyAsync(person.Id, new CompanyRequest { LegalName = "X" }, Cancellation), "party.not_found");
    }

    [Fact]
    public async Task A_role_can_be_voided_unless_it_is_in_use()
    {
        var owner = await _world.AddPersonAsync("Owner", PartyRole.Owner, PartyRole.Tenant);
        await _world.AddPropertyAsync(ownerId: owner.Id);

        Expect.Fails(await _world.Parties.VoidRoleAsync(owner.Id, PartyRole.Owner, "Sold", Cancellation), "party.role_in_use");
        Expect.Invalid(await _world.Parties.VoidRoleAsync(owner.Id, PartyRole.Tenant, null, Cancellation), "Reason");
        var changed = (await _world.Parties.VoidRoleAsync(owner.Id, PartyRole.Tenant, "Added by mistake", Cancellation)).Value;
        Assert.Equal([PartyRole.Owner], changed.Roles);
        Assert.Equal([(PartyRole.Tenant, "Added by mistake")], changed.VoidedRoles.Select(voided => (voided.Role, voided.Voided.Reason)));
        Expect.Fails(await _world.Parties.VoidRoleAsync(owner.Id, PartyRole.Tenant, "Again", Cancellation), "party.role_not_found");

        _world.OpenLeases.Open.Add(owner.Id);
        await _world.Parties.AddRoleAsync(owner.Id, PartyRole.Guarantor, Cancellation);
        Expect.Fails(await _world.Parties.VoidRoleAsync(owner.Id, PartyRole.Guarantor, "Left", Cancellation), "party.role_in_use");
    }

    [Fact]
    public async Task A_party_in_use_cannot_be_archived()
    {
        var owner = await _world.AddPersonAsync("Owner", PartyRole.Owner);
        var property = await _world.AddPropertyAsync(ownerId: owner.Id);
        Expect.Fails(await _world.Parties.ArchiveAsync(owner.Id, Cancellation), "party.owns_property");

        await _world.Properties.ArchiveAsync(property.Id, Cancellation);
        _world.OpenLeases.Open.Add(owner.Id);
        Expect.Fails(await _world.Parties.ArchiveAsync(owner.Id, Cancellation), "party.has_open_lease");

        _world.OpenLeases.Open.Clear();
        Assert.Equal(RecordStatus.Archived, (await _world.Parties.ArchiveAsync(owner.Id, Cancellation)).Value.Status);
    }

    [Fact]
    public async Task An_archived_party_is_hidden_and_locked_until_restored()
    {
        var person = await _world.AddPersonAsync();
        await _world.Parties.ArchiveAsync(person.Id, Cancellation);

        Expect.Fails(await _world.Parties.AddRoleAsync(person.Id, PartyRole.Tenant, Cancellation), "party.archived");
        Assert.Empty((await _world.Parties.SearchAsync(new PartySearch(), new PageRequest(1, 10), Cancellation)).Items);
        Assert.Single((await _world.Parties.SearchAsync(new PartySearch(IncludeArchived: true), new PageRequest(1, 10), Cancellation)).Items);

        await _world.Parties.RestoreAsync(person.Id, Cancellation);
        Assert.True((await _world.Parties.AddRoleAsync(person.Id, PartyRole.Tenant, Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task Another_organization_sees_nothing_and_shares_no_duplicates()
    {
        var request = new NewCompanyRequest { LegalName = "Test Ltd", RegistrationNumber = "CPR/1" };
        var company = (await _world.Parties.RegisterCompanyAsync(request, Cancellation)).Value;

        _world.Organization.Id = 2;

        Expect.Fails(await _world.Parties.GetAsync(company.Id, Cancellation), "party.not_found");
        Expect.Fails(await _world.Parties.ArchiveAsync(company.Id, Cancellation), "party.not_found");
        Assert.Empty((await _world.Parties.SearchAsync(new PartySearch(), new PageRequest(1, 10), Cancellation)).Items);
        Assert.True((await _world.Parties.RegisterCompanyAsync(request, Cancellation)).IsSuccess);
    }
}
