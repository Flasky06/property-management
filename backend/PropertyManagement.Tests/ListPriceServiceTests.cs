using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Tests;

public sealed class ListPriceServiceTests
{
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly April = new(2027, 4, 1);

    private readonly TestWorld _world = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(1, IntervalUnit.Week)]
    [InlineData(1, IntervalUnit.Month)]
    [InlineData(3, IntervalUnit.Month)]
    [InlineData(1, IntervalUnit.Year)]
    [InlineData(5, IntervalUnit.Month)]
    [InlineData(null, null)]
    public async Task Any_payment_frequency_can_be_priced(int? count, IntervalUnit? unit)
    {
        var shop = await _world.AddUnitAsync("SHOP");

        var price = await _world.Prices.SetForUnitAsync(shop.Id, await _world.RentAsync(90_000, January, count, unit), Cancellation);

        Assert.Equal((count, unit), (price.Value.IntervalCount, price.Value.IntervalUnit));
    }

    [Theory]
    [InlineData(null, "UGX")]
    [InlineData(" ", "UGX")]
    [InlineData("usd", "USD")]
    public async Task Prices_use_the_organizations_currency_unless_another_is_given(string? given, string saved)
    {
        _world.Organization.CurrencyCode = "UGX";
        var unit = await _world.AddUnitAsync();
        var rent = await _world.RentAsync(1000, TestWorld.Today);

        var price = await _world.Prices.SetForUnitAsync(unit.Id, rent with { CurrencyCode = given }, Cancellation);

        Assert.Equal(saved, price.Value.CurrencyCode);
    }

    [Fact]
    public async Task A_later_price_takes_over_on_its_first_day()
    {
        var unit = await _world.AddUnitAsync();
        await _world.Prices.SetForCategoryAsync(unit.UnitCategoryId, await _world.RentAsync(20_000, January), Cancellation);
        await _world.Prices.SetForCategoryAsync(unit.UnitCategoryId, await _world.RentAsync(22_000, April), Cancellation);

        Assert.Empty(await AmountsAsync(unit.Id, January.AddDays(-1)));
        Assert.Equal([20_000m], await AmountsAsync(unit.Id, April.AddDays(-1)));
        Assert.Equal([22_000m], await AmountsAsync(unit.Id, April));
    }

    [Fact]
    public async Task A_unit_price_wins_for_its_own_charge_only()
    {
        var unit = await _world.AddUnitAsync();
        await _world.Prices.SetForCategoryAsync(unit.UnitCategoryId, await _world.RentAsync(20_000, January), Cancellation);
        await _world.Prices.SetForCategoryAsync(unit.UnitCategoryId, await DepositAsync(20_000, January), Cancellation);
        await _world.Prices.SetForUnitAsync(unit.Id, await _world.RentAsync(18_000, April), Cancellation);

        var prices = (await _world.Prices.GetForUnitAsync(unit.Id, April, Cancellation)).Value;

        Assert.Equal([(18_000m, false), (20_000m, true)], prices.Select(price => (price.Amount, price.IsInherited)));
        Assert.Equal([20_000m, 20_000m], await AmountsAsync(unit.Id, January));
    }

    [Fact]
    public async Task A_whole_unit_price_is_never_used_for_a_bed()
    {
        var category = await _world.AddCategoryAsync((await _world.AddPropertyAsync()).Id);
        var whole = await _world.AddUnitAsync(category, "A1");
        var byBed = (await _world.Units.CreateAsync(
            category.PropertyId,
            new UnitRequest { UnitCategoryId = category.Id, UnitNumber = "A2", LettingMode = LettingMode.BySpace },
            Cancellation)).Value;
        await _world.Prices.SetForCategoryAsync(category.Id, await _world.RentAsync(50_000, January), Cancellation);

        Assert.Equal([50_000m], await AmountsAsync(whole.Id, January));
        Assert.Empty(await AmountsAsync(byBed.Id, January));

        await _world.Prices.SetForCategoryAsync(
            category.Id, await _world.RentAsync(9_000, January, lettingMode: LettingMode.BySpace), Cancellation);
        Assert.Equal([50_000m], await AmountsAsync(whole.Id, January));
        Assert.Equal([9_000m], await AmountsAsync(byBed.Id, January));
    }

    [Fact]
    public async Task An_ended_price_does_not_bring_back_an_older_one()
    {
        var unit = await _world.AddUnitAsync();
        await _world.Prices.SetForUnitAsync(unit.Id, await _world.RentAsync(20_000, January), Cancellation);
        var second = (await _world.Prices.SetForUnitAsync(unit.Id, await _world.RentAsync(22_000, April), Cancellation)).Value;

        Expect.Invalid(await _world.Prices.EndAsync(second.Id, April.AddDays(-1), Cancellation), "LastDay");
        await _world.Prices.EndAsync(second.Id, April.AddDays(29), Cancellation);

        Assert.Equal([22_000m], await AmountsAsync(unit.Id, April.AddDays(29)));
        Assert.Empty(await AmountsAsync(unit.Id, April.AddDays(30)));
    }

    [Fact]
    public async Task Only_a_future_price_can_be_voided_and_the_current_one_then_carries_on()
    {
        var unit = await _world.AddUnitAsync();
        var current = (await _world.Prices.SetForUnitAsync(unit.Id, await _world.RentAsync(20_000, TestWorld.Today), Cancellation)).Value;
        var future = (await _world.Prices.SetForUnitAsync(unit.Id, await _world.RentAsync(22_000, April), Cancellation)).Value;

        Expect.Fails(await _world.Prices.VoidAsync(current.Id, "Mistake", Cancellation), "list_price.already_started");
        Expect.Invalid(await _world.Prices.VoidAsync(future.Id, " ", Cancellation), "Reason");
        Assert.True((await _world.Prices.VoidAsync(future.Id, "Typed the wrong amount", Cancellation)).IsSuccess);
        Assert.Equal([20_000m], await AmountsAsync(unit.Id, April));

        // It stays in the history, can no longer be changed, and leaves its start day free for the right price.
        var history = (await _world.Prices.ListHistoryForUnitAsync(unit.Id, Cancellation)).Value;
        Assert.Equal([null, "Typed the wrong amount"], history.Select(price => price.Voided?.Reason));
        Assert.Equal(TestUserOnDuty.UserId, history[1].Voided!.ByUserId);
        Expect.Fails(await _world.Prices.VoidAsync(future.Id, "Again", Cancellation), "list_price.already_voided");
        Expect.Fails(await _world.Prices.EndAsync(future.Id, April.AddDays(9), Cancellation), "list_price.already_voided");
        await _world.Prices.SetForUnitAsync(unit.Id, await _world.RentAsync(22_500, April), Cancellation);
        Assert.Equal([22_500m], await AmountsAsync(unit.Id, April));
    }

    [Fact]
    public async Task Two_prices_for_a_charge_cannot_start_on_one_day()
    {
        var unit = await _world.AddUnitAsync();
        await _world.Prices.SetForUnitAsync(unit.Id, await _world.RentAsync(20_000, January), Cancellation);

        Expect.Fails(await _world.Prices.SetForUnitAsync(unit.Id, await _world.RentAsync(21_000, January), Cancellation), "list_price.duplicate_start");
        Assert.True((await _world.Prices.SetForUnitAsync(unit.Id, await DepositAsync(21_000, January), Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task Zero_is_allowed_so_that_one_unit_can_opt_out()
    {
        var unit = await _world.AddUnitAsync();
        await _world.Prices.SetForCategoryAsync(unit.UnitCategoryId, await _world.RentAsync(20_000, January), Cancellation);
        await _world.Prices.SetForUnitAsync(unit.Id, await _world.RentAsync(0, January), Cancellation);

        Assert.Equal([0m], await AmountsAsync(unit.Id, January));
    }

    [Fact]
    public async Task Wrong_prices_are_refused()
    {
        var unit = await _world.AddUnitAsync();
        var rent = await _world.RentAsync(100, January);

        await ExpectInvalidAsync(new ListPriceRequest(), "ChargeTypeId", "Amount", "EffectiveFrom");
        await ExpectInvalidAsync(rent with { Amount = -1 }, "Amount");
        await ExpectInvalidAsync(rent with { Amount = 1.00001m }, "Amount");
        await ExpectInvalidAsync(rent with { CurrencyCode = "KE" }, "CurrencyCode");
        await ExpectInvalidAsync(rent with { CurrencyCode = "KEX" }, "CurrencyCode");
        await ExpectInvalidAsync(rent with { IntervalUnit = null }, "IntervalCount");
        await ExpectInvalidAsync(rent with { IntervalCount = 0 }, "IntervalCount");
        await ExpectInvalidAsync(await DepositAsync(100, January) with { IntervalCount = 1, IntervalUnit = IntervalUnit.Month }, "IntervalCount");

        async Task ExpectInvalidAsync(ListPriceRequest request, params string[] fields) =>
            Expect.Invalid(await _world.Prices.SetForUnitAsync(unit.Id, request, Cancellation), fields);
    }

    private async Task<ListPriceRequest> DepositAsync(decimal amount, DateOnly from) =>
        await _world.RentAsync(amount, from, count: null, unit: null) with
        {
            ChargeTypeId = await _world.GetChargeIdAsync(ChargeCategory.SecurityDeposit),
        };

    private async Task<IEnumerable<decimal>> AmountsAsync(Guid unitId, DateOnly onDay) =>
        (await _world.Prices.GetForUnitAsync(unitId, onDay, Cancellation)).Value.Select(price => price.Amount);
}
