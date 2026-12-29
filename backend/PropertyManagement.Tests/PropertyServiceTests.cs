using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Tests;

public sealed class PropertyServiceTests
{
    private readonly TestWorld _world = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Required_details_are_checked()
    {
        Expect.Invalid(
            await _world.Properties.CreateAsync(new PropertyRequest { Code = "no spaces", CountryCode = "K1" }, Cancellation),
            "Code", "Name", "PropertyType", "AddressLine", "City", "CountryCode");
    }

    [Fact]
    public async Task Codes_are_unique_whatever_their_case()
    {
        var property = await _world.AddPropertyAsync("block-a");

        Assert.Equal("BLOCK-A", property.Code);
        Expect.Fails(await _world.Properties.CreateAsync(TestWorld.PropertyRequest("Block-A"), Cancellation), "property.duplicate_code");
        Assert.True((await _world.Properties.UpdateAsync(property.Id, TestWorld.PropertyRequest("BLOCK-A"), Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task The_owner_must_have_the_owner_role_and_not_be_archived()
    {
        var tenant = await _world.AddPersonAsync("Tenant", PartyRole.Tenant);
        var archived = await _world.AddPersonAsync("Archived", PartyRole.Owner);
        await _world.Parties.ArchiveAsync(archived.Id, Cancellation);

        foreach (var ownerId in new[] { tenant.Id, archived.Id, Guid.NewGuid() })
        {
            Expect.Invalid(await _world.Properties.CreateAsync(TestWorld.PropertyRequest(ownerId: ownerId), Cancellation), "OwnerPartyId");
        }
    }

    [Fact]
    public async Task A_property_with_an_open_lease_cannot_be_archived()
    {
        var property = await _world.AddPropertyAsync();
        _world.OpenLeases.Open.Add(property.Id);

        Expect.Fails(await _world.Properties.ArchiveAsync(property.Id, Cancellation), "property.has_open_lease");
    }

    [Fact]
    public async Task Nothing_in_an_archived_property_can_change()
    {
        var category = await _world.AddCategoryAsync((await _world.AddPropertyAsync()).Id);
        var unit = await _world.AddUnitAsync(category);
        await _world.Properties.ArchiveAsync(category.PropertyId, Cancellation);

        Expect.Fails(await _world.Properties.UpdateAsync(category.PropertyId, TestWorld.PropertyRequest(), Cancellation), "property.archived");
        Expect.Fails(await _world.Categories.SetActiveAsync(category.Id, false, Cancellation), "property.archived");
        Expect.Fails(await _world.Units.SetStatusAsync(unit.Id, OperationalStatus.Retired, Cancellation), "property.archived");
        Expect.Fails(await _world.Prices.SetForUnitAsync(unit.Id, await _world.RentAsync(1, TestWorld.Today), Cancellation), "property.archived");
        Expect.Fails(await _world.Prices.SetForCategoryAsync(category.Id, await _world.RentAsync(1, TestWorld.Today), Cancellation), "property.archived");
    }

    [Fact]
    public async Task A_property_is_not_restored_to_an_archived_owner()
    {
        var owner = await _world.AddPersonAsync("Owner", PartyRole.Owner);
        var property = await _world.AddPropertyAsync(ownerId: owner.Id);
        await _world.Properties.ArchiveAsync(property.Id, Cancellation);
        await _world.Parties.ArchiveAsync(owner.Id, Cancellation);

        Expect.Fails(await _world.Properties.RestoreAsync(property.Id, Cancellation), "property.owner_unavailable");

        await _world.Parties.RestoreAsync(owner.Id, Cancellation);
        Assert.Equal(RecordStatus.Active, (await _world.Properties.RestoreAsync(property.Id, Cancellation)).Value.Status);
    }

    [Fact]
    public async Task Search_returns_one_page_and_the_full_count()
    {
        foreach (var code in new[] { "A1", "A2", "A3", "B1" })
        {
            await _world.AddPropertyAsync(code);
        }

        var page = await _world.Properties.SearchAsync(new PropertySearch("a"), new PageRequest(2, 2), Cancellation);
        var byCode = await _world.Properties.SearchAsync(new PropertySearch("b1"), new PageRequest(1, 2), Cancellation);

        Assert.Equal((1, 3), (page.Items.Count, page.TotalCount));
        Assert.Equal((1, 1), (byCode.Items.Count, byCode.TotalCount));
    }

    [Fact]
    public async Task Another_organization_cannot_reach_a_property_or_anything_in_it()
    {
        var unit = await _world.AddUnitAsync();
        _world.Organization.Id = 2;

        Expect.Fails(await _world.Properties.GetAsync(unit.PropertyId, Cancellation), "property.not_found");
        Expect.Fails(await _world.Categories.GetAsync(unit.UnitCategoryId, Cancellation), "unit_category.not_found");
        Expect.Fails(await _world.Units.GetAsync(unit.Id, Cancellation), "unit.not_found");
        Expect.Fails(await _world.Prices.GetForUnitAsync(unit.Id, null, Cancellation), "unit.not_found");
        Assert.True((await _world.Properties.CreateAsync(TestWorld.PropertyRequest("P1"), Cancellation)).IsSuccess);
    }
}
