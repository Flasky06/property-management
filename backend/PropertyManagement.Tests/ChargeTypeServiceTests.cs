using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Tests;

public sealed class ChargeTypeServiceTests
{
    private static readonly NewChargeTypeRequest Internet = new()
    {
        Code = "internet", Name = "Internet", Category = ChargeCategory.Utility, BillingTiming = BillingTiming.Advance, Calculation = ChargeCalculation.Fixed,
    };

    private readonly TestWorld _world = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rent_starts_in_advance_and_water_and_electricity_after_use_by_meter()
    {
        await _world.ChargeTypes.AddMissingDefaultsAsync(Cancellation);
        await _world.ChargeTypes.AddMissingDefaultsAsync(Cancellation);

        var charges = (await _world.ChargeTypes.ListAsync(Cancellation)).ToDictionary(charge => charge.Code, charge => (charge.BillingTiming, charge.Calculation, charge.UnitOfMeasure));

        Assert.Equal((BillingTiming.Advance, ChargeCalculation.Fixed, null), charges["BASE_RENT"]);
        Assert.Equal((BillingTiming.Arrears, ChargeCalculation.Usage, "m³"), charges["WATER"]);
        Assert.Equal((BillingTiming.Arrears, ChargeCalculation.Usage, "kWh"), charges["ELECTRICITY"]);
        Assert.Equal((BillingTiming.Advance, ChargeCalculation.Fixed, null), charges["GARBAGE"]);
        Assert.Equal((BillingTiming.Advance, ChargeCalculation.Fixed, null), charges["PARKING"]);
    }

    [Fact]
    public async Task An_organization_can_add_its_own_charge_change_how_it_works_and_turn_it_off()
    {
        var added = (await _world.ChargeTypes.CreateAsync(Internet, Cancellation)).Value;
        Assert.Equal(("INTERNET", true), (added.Code, added.IsActive));

        var changed = (await _world.ChargeTypes.UpdateAsync(
            added.Id,
            new ChargeTypeRequest { Name = "Fibre", BillingTiming = BillingTiming.Arrears, Calculation = ChargeCalculation.Usage, UnitOfMeasure = "GB", IsActive = false },
            Cancellation)).Value;

        Assert.Equal(new ChargeTypeResponse(added.Id, "INTERNET", "Fibre", ChargeCategory.Utility, BillingTiming.Arrears, ChargeCalculation.Usage, "GB", false), changed);
        Assert.Contains(changed, await _world.ChargeTypes.ListAsync(Cancellation));
        Expect.Fails(await _world.ChargeTypes.CreateAsync(Internet, Cancellation), "charge_type.duplicate_code");
    }

    [Fact]
    public async Task A_charge_needs_all_its_settings_and_a_unit_of_measure_only_if_it_follows_usage()
    {
        Expect.Invalid(await _world.ChargeTypes.CreateAsync(new NewChargeTypeRequest(), Cancellation), "Code", "Name", "Category", "BillingTiming", "Calculation");
        Expect.Invalid(await _world.ChargeTypes.CreateAsync(Internet with { Calculation = ChargeCalculation.Usage }, Cancellation), "UnitOfMeasure");
        Expect.Invalid(await _world.ChargeTypes.CreateAsync(Internet with { UnitOfMeasure = "GB" }, Cancellation), "UnitOfMeasure");
        Expect.Invalid(await _world.ChargeTypes.CreateAsync(Internet with { Code = "two words" }, Cancellation), "Code");
        Expect.Invalid(await _world.ChargeTypes.CreateAsync(Internet with { Category = ChargeCategory.BaseRent }, Cancellation), "Category");
    }

    [Fact]
    public async Task Rent_can_be_paid_in_arrears_but_rent_and_deposit_cannot_be_metered_or_turned_off()
    {
        var rent = await _world.GetChargeIdAsync(ChargeCategory.BaseRent);
        var deposit = await _world.GetChargeIdAsync(ChargeCategory.SecurityDeposit);
        var fixedInArrears = new ChargeTypeRequest { Name = "Rent", BillingTiming = BillingTiming.Arrears, Calculation = ChargeCalculation.Fixed };

        Assert.True((await _world.ChargeTypes.UpdateAsync(rent, fixedInArrears, Cancellation)).IsSuccess);
        Expect.Invalid(await _world.ChargeTypes.UpdateAsync(deposit, fixedInArrears, Cancellation), "BillingTiming");
        Expect.Invalid(
            await _world.ChargeTypes.UpdateAsync(rent, fixedInArrears with { Calculation = ChargeCalculation.Usage, UnitOfMeasure = "kWh", IsActive = false }, Cancellation),
            "Calculation", "IsActive");
        Expect.Fails(await _world.ChargeTypes.UpdateAsync(Guid.NewGuid(), fixedInArrears, Cancellation), "charge_type.not_found");
    }

    [Fact]
    public async Task What_a_saved_price_means_cannot_be_changed_under_it()
    {
        var unit = await _world.AddUnitAsync();
        var charge = (await _world.ChargeTypes.CreateAsync(Internet, Cancellation)).Value;
        var metered = new ChargeTypeRequest { Name = "Internet", BillingTiming = BillingTiming.Arrears, Calculation = ChargeCalculation.Usage, UnitOfMeasure = "GB" };
        var price = (await _world.Prices.SetForUnitAsync(unit.Id, await _world.RentAsync(500, TestWorld.Today.AddDays(10)) with { ChargeTypeId = charge.Id }, Cancellation)).Value;

        Expect.Fails(await _world.ChargeTypes.UpdateAsync(charge.Id, metered, Cancellation), "charge_type.has_prices");
        Assert.Equal(ChargeCalculation.Fixed, (await _world.ChargeTypes.ListAsync(Cancellation)).Single(saved => saved.Id == charge.Id).Calculation);
        Assert.True((await _world.ChargeTypes.UpdateAsync(charge.Id, metered with { Calculation = ChargeCalculation.Fixed, UnitOfMeasure = null }, Cancellation)).IsSuccess);

        await _world.Prices.VoidAsync(price.Id, "Set by mistake", Cancellation);
        Assert.True((await _world.ChargeTypes.UpdateAsync(charge.Id, metered, Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task A_charge_that_is_turned_off_gets_no_new_prices()
    {
        var unit = await _world.AddUnitAsync();
        var charge = (await _world.ChargeTypes.CreateAsync(Internet with { IsActive = false }, Cancellation)).Value;

        Expect.Invalid(await _world.Prices.SetForUnitAsync(unit.Id, await _world.RentAsync(500, TestWorld.Today) with { ChargeTypeId = charge.Id }, Cancellation), "ChargeTypeId");
    }

    [Fact]
    public async Task Each_organization_has_its_own_charges()
    {
        var charge = (await _world.ChargeTypes.CreateAsync(Internet, Cancellation)).Value;

        _world.Organization.Id = 2;

        Assert.Empty(await _world.ChargeTypes.ListAsync(Cancellation));
        Expect.Fails(await _world.ChargeTypes.UpdateAsync(charge.Id, Internet, Cancellation), "charge_type.not_found");
        Assert.True((await _world.ChargeTypes.CreateAsync(Internet, Cancellation)).IsSuccess);
    }
}
