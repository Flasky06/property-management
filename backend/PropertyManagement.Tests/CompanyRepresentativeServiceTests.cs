using PropertyManagement.Models;

namespace PropertyManagement.Tests;

public sealed class CompanyRepresentativeServiceTests
{
    private static readonly DateOnly From = new(2027, 1, 1);

    private readonly TestWorld _world = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_company_can_have_several_representatives_at_once()
    {
        var company = await _world.AddCompanyAsync();
        var first = await _world.AddPersonAsync("First");
        var second = await _world.AddPersonAsync("Second");

        await AuthorizeAsync(company.Id, first.Id, From);
        await AuthorizeAsync(company.Id, second.Id, From.AddMonths(1));

        Assert.Equal(["Test First", "Test Second"], await NamesAsync(company.Id, onDay: null));
        Assert.Equal(["Test First"], await NamesAsync(company.Id, From));
    }

    [Fact]
    public async Task Authority_needs_a_purpose_a_person_and_a_start()
    {
        var company = await _world.AddCompanyAsync();

        var result = await _world.Representatives.AuthorizeAsync(
            company.Id, new RepresentativeRequest { PersonId = company.Id, AuthorizedTo = From }, Cancellation);

        Expect.Invalid(result, "PersonId", "CanSign", "AuthorizedFrom");
    }

    [Fact]
    public async Task The_same_person_cannot_hold_overlapping_authority()
    {
        var company = await _world.AddCompanyAsync();
        var person = await _world.AddPersonAsync();
        var first = await AuthorizeAsync(company.Id, person.Id, From);

        Expect.Fails(await AuthorizeAsync(company.Id, person.Id, From.AddYears(1)), "representative.already_authorized");

        await _world.Representatives.EndAsync(company.Id, first.Value.Id, From.AddDays(30), Cancellation);
        Expect.Fails(await AuthorizeAsync(company.Id, person.Id, From.AddDays(30)), "representative.already_authorized");
        Assert.True((await AuthorizeAsync(company.Id, person.Id, From.AddDays(31))).IsSuccess);
    }

    [Fact]
    public async Task Authority_can_be_shortened_but_not_extended()
    {
        var company = await _world.AddCompanyAsync();
        var representative = (await AuthorizeAsync(company.Id, (await _world.AddPersonAsync()).Id, From)).Value;

        await _world.Representatives.EndAsync(company.Id, representative.Id, From.AddDays(10), Cancellation);

        Expect.Invalid(await _world.Representatives.EndAsync(company.Id, representative.Id, From.AddDays(11), Cancellation), "LastDay");
        Expect.Invalid(await _world.Representatives.EndAsync(company.Id, representative.Id, From.AddDays(-1), Cancellation), "LastDay");
        Assert.True((await _world.Representatives.EndAsync(company.Id, representative.Id, From.AddDays(5), Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task A_person_with_current_authority_cannot_be_archived()
    {
        var company = await _world.AddCompanyAsync();
        var person = await _world.AddPersonAsync();
        var representative = (await AuthorizeAsync(company.Id, person.Id, From)).Value;

        Expect.Fails(await _world.Parties.ArchiveAsync(person.Id, Cancellation), "party.represents_company");

        await _world.Representatives.EndAsync(company.Id, representative.Id, TestWorld.Today.AddDays(-1), Cancellation);
        Assert.True((await _world.Parties.ArchiveAsync(person.Id, Cancellation)).IsSuccess);
        Assert.Equal(["Test Person"], await NamesAsync(company.Id, onDay: null));
    }

    private Task<Result<RepresentativeResponse>> AuthorizeAsync(Guid companyId, Guid personId, DateOnly from) =>
        _world.Representatives.AuthorizeAsync(
            companyId, new RepresentativeRequest { PersonId = personId, CanSign = true, AuthorizedFrom = from }, Cancellation);

    private async Task<IEnumerable<string>> NamesAsync(Guid companyId, DateOnly? onDay) =>
        (await _world.Representatives.ListAsync(companyId, onDay, Cancellation)).Value.Select(representative => representative.PersonName);
}
