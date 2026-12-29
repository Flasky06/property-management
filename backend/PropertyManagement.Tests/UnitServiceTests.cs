using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Tests;

public sealed class UnitServiceTests
{
    private readonly TestWorld _world = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task One_mixed_use_property_holds_shops_offices_flats_and_hostel_beds()
    {
        var property = await _world.AddPropertyAsync(type: PropertyType.MixedUse);
        var shop = await _world.AddUnitAsync(await _world.AddCategoryAsync(property.Id, "SHOP"), "G1");
        var office = await _world.AddUnitAsync(await _world.AddCategoryAsync(property.Id, "OFFICE"), "101");
        var flat = await _world.AddUnitAsync(await _world.AddCategoryAsync(property.Id, "APARTMENT"), "201");
        var hostel = await _world.AddUnitAsync(await _world.AddCategoryAsync(property.Id, "HOSTEL_ROOM", LettingMode.BySpace), "301");
        await _world.Units.AddSpaceAsync(hostel.Id, "Bed A", Cancellation);
        hostel = (await _world.Units.AddSpaceAsync(hostel.Id, "Bed B", Cancellation)).Value;

        Assert.Equal([UsageClass.Commercial, UsageClass.Commercial], [shop.UsageClass, office.UsageClass]);
        Assert.Equal([UsageClass.Residential, UsageClass.Residential], [flat.UsageClass, hostel.UsageClass]);
        Assert.Equal(["Bed A", "Bed B"], hostel.Spaces.Select(space => space.Label));
    }

    [Fact]
    public async Task The_property_type_does_not_limit_what_its_units_are()
    {
        var property = await _world.AddPropertyAsync(type: PropertyType.Residential);

        Assert.Equal(UsageClass.Commercial, (await _world.AddCategoryAsync(property.Id, "SHOP")).Kind.UsageClass);
    }

    [Fact]
    public async Task A_category_must_belong_to_the_same_property_and_be_active()
    {
        var category = await _world.AddCategoryAsync((await _world.AddPropertyAsync("P1")).Id);
        var other = await _world.AddCategoryAsync((await _world.AddPropertyAsync("P2")).Id);
        var unit = await _world.AddUnitAsync(category);
        await _world.Categories.SetActiveAsync(category.Id, false, Cancellation);

        Expect.Invalid(await CreateAsync(category.PropertyId, other.Id, "A2"), "UnitCategoryId");
        Expect.Invalid(await CreateAsync(category.PropertyId, category.Id, "A2"), "UnitCategoryId");

        // A unit already in the category can still be edited.
        Assert.True((await _world.Units.UpdateAsync(
            unit.Id, new UnitRequest { UnitCategoryId = category.Id, UnitNumber = "A9" }, Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task Unit_numbers_are_unique_within_a_property_only()
    {
        var first = await _world.AddCategoryAsync((await _world.AddPropertyAsync("P1")).Id);
        var second = await _world.AddCategoryAsync((await _world.AddPropertyAsync("P2")).Id);
        await _world.AddUnitAsync(first, "A1");

        Expect.Fails(await CreateAsync(first.PropertyId, first.Id, "a1"), "unit.duplicate_number");
        Assert.True((await CreateAsync(second.PropertyId, second.Id, "A1")).IsSuccess);
    }

    [Fact]
    public async Task Changing_a_category_default_leaves_existing_units_alone()
    {
        var category = await _world.AddCategoryAsync((await _world.AddPropertyAsync()).Id);
        var existing = await _world.AddUnitAsync(category, "A1");

        await _world.Categories.UpdateAsync(
            category.Id, new UnitCategoryRequest { Name = category.Name, LettingMode = LettingMode.BySpace }, Cancellation);

        Assert.Equal(LettingMode.WholeUnit, (await _world.Units.GetAsync(existing.Id, Cancellation)).Value.LettingMode);
        Assert.Equal(LettingMode.BySpace, (await _world.AddUnitAsync(category, "A2")).LettingMode);
    }

    [Fact]
    public async Task How_a_unit_is_let_cannot_change_during_a_lease_or_while_it_has_spaces()
    {
        var unit = await _world.AddUnitAsync("HOSTEL_ROOM", LettingMode.BySpace);
        var bed = (await _world.Units.AddSpaceAsync(unit.Id, "Bed A", Cancellation)).Value.Spaces.Single();
        var asWhole = new UnitRequest { UnitCategoryId = unit.UnitCategoryId, UnitNumber = "A1", LettingMode = LettingMode.WholeUnit };

        Expect.Fails(await _world.Units.UpdateAsync(unit.Id, asWhole, Cancellation), "unit.has_spaces");

        await _world.Units.SetSpaceStatusAsync(unit.Id, bed.Id, OperationalStatus.Retired, Cancellation);
        _world.OpenLeases.Open.Add(unit.Id);
        Expect.Fails(await _world.Units.UpdateAsync(unit.Id, asWhole, Cancellation), "unit.has_open_lease");

        _world.OpenLeases.Open.Clear();
        Assert.Equal(LettingMode.WholeUnit, (await _world.Units.UpdateAsync(unit.Id, asWhole, Cancellation)).Value.LettingMode);
        Expect.Fails(await _world.Units.SetSpaceStatusAsync(unit.Id, bed.Id, OperationalStatus.Available, Cancellation), "unit.not_let_by_space");
        Expect.Fails(await _world.Units.AddSpaceAsync(unit.Id, "Bed B", Cancellation), "unit.not_let_by_space");
    }

    [Fact]
    public async Task A_leased_unit_can_go_out_of_service_but_not_be_retired()
    {
        var unit = await _world.AddUnitAsync();
        _world.OpenLeases.Open.Add(unit.Id);

        Expect.Fails(await _world.Units.SetStatusAsync(unit.Id, OperationalStatus.Retired, Cancellation), "unit.has_open_lease");
        Assert.Equal(
            OperationalStatus.OutOfService,
            (await _world.Units.SetStatusAsync(unit.Id, OperationalStatus.OutOfService, Cancellation)).Value.OperationalStatus);
    }

    [Fact]
    public async Task A_leased_bed_cannot_be_retired_and_labels_are_unique()
    {
        var unit = await _world.AddUnitAsync("HOSTEL_ROOM", LettingMode.BySpace);
        var bed = (await _world.Units.AddSpaceAsync(unit.Id, "Bed A", Cancellation)).Value.Spaces.Single();
        _world.OpenLeases.Open.Add(bed.Id);

        Expect.Fails(await _world.Units.SetSpaceStatusAsync(unit.Id, bed.Id, OperationalStatus.Retired, Cancellation), "unit_space.has_open_lease");
        Expect.Fails(await _world.Units.AddSpaceAsync(unit.Id, "bed a", Cancellation), "unit_space.duplicate_label");
    }

    [Fact]
    public async Task A_unit_value_replaces_the_category_value_and_falls_back_when_removed()
    {
        var unit = await _world.AddUnitAsync("WAREHOUSE");
        var load = await _world.AddAttributeAsync("floor_load");
        var height = await _world.AddAttributeAsync("height");
        await _world.Categories.SetAttributesAsync(unit.UnitCategoryId, [new(load.Id, Number: 5), new(height.Id, Number: 8)], Cancellation);

        var overridden = (await _world.Units.SetAttributesAsync(unit.Id, [new(load.Id, Number: 7)], Cancellation)).Value;
        Assert.Equal([(7m, false), (8m, true)], overridden.Attributes.Select(value => (value.Number!.Value, value.IsInherited)));

        var restored = (await _world.Units.SetAttributesAsync(unit.Id, [], Cancellation)).Value;
        Assert.Equal([(5m, true), (8m, true)], restored.Attributes.Select(value => (value.Number!.Value, value.IsInherited)));
    }

    [Fact]
    public async Task Attribute_values_must_fit_their_definition()
    {
        var unit = await _world.AddUnitAsync("APARTMENT");
        var number = await _world.AddAttributeAsync("floor_load");
        var text = await _world.AddAttributeAsync("view", AttributeDataType.Text);
        var commercialOnly = await _world.AddAttributeAsync("frontage", usageClass: UsageClass.Commercial);

        Expect.Invalid(
            await _world.Units.SetAttributesAsync(
                unit.Id,
                [
                    new(number.Id, Text: "five"),
                    new(text.Id, Text: "Sea", Number: 1),
                    new(commercialOnly.Id, Number: 3),
                    new(Guid.NewGuid(), Number: 1),
                    new(number.Id, Number: 5),
                ],
                Cancellation),
            "Attributes[0]", "Attributes[1]", "Attributes[2]", "Attributes[3]", "Attributes[4]");
    }

    [Fact]
    public async Task A_unit_cannot_move_to_a_category_its_attributes_do_not_fit()
    {
        var shops = await _world.AddCategoryAsync((await _world.AddPropertyAsync()).Id, "SHOP");
        var flats = await _world.AddCategoryAsync(shops.PropertyId, "APARTMENT");
        var unit = await _world.AddUnitAsync(shops);
        var frontage = await _world.AddAttributeAsync("frontage", usageClass: UsageClass.Commercial);
        await _world.Units.SetAttributesAsync(unit.Id, [new(frontage.Id, Number: 6)], Cancellation);
        var move = new UnitRequest { UnitCategoryId = flats.Id, UnitNumber = "A1" };

        Expect.Fails(await _world.Units.UpdateAsync(unit.Id, move, Cancellation), "unit.attribute_does_not_fit");

        await _world.Units.SetAttributesAsync(unit.Id, [], Cancellation);
        Assert.Equal(UsageClass.Residential, (await _world.Units.UpdateAsync(unit.Id, move, Cancellation)).Value.UsageClass);
    }

    [Fact]
    public async Task Standard_unit_kinds_are_added_once_and_keep_their_new_names()
    {
        var shopId = await _world.GetKindIdAsync("SHOP");
        await _world.UnitKinds.RenameAsync(shopId, "Kiosk", Cancellation);
        await _world.UnitKinds.AddMissingDefaultsAsync(Cancellation);

        var kinds = await _world.UnitKinds.ListAsync(Cancellation);
        Assert.Equal(11, kinds.Count);
        Assert.Equal("Kiosk", kinds.Single(kind => kind.Id == shopId).Name);
        Expect.Fails(
            await _world.UnitKinds.CreateAsync(new UnitKindRequest { Code = "shop", Name = "Shop", UsageClass = UsageClass.Commercial }, Cancellation),
            "unit_kind.duplicate_code");
    }

    private Task<Result<UnitResponse>> CreateAsync(Guid propertyId, Guid categoryId, string number) =>
        _world.Units.CreateAsync(propertyId, new UnitRequest { UnitCategoryId = categoryId, UnitNumber = number }, Cancellation);
}
