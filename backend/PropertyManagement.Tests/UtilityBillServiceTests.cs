using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Tests;

/// <summary>Today is 15 January 2027.</summary>
public sealed class UtilityBillServiceTests
{
    private static readonly DateOnly November = new(2026, 11, 1);
    private static readonly DateOnly December = new(2026, 12, 1);
    private static readonly DateOnly January = new(2027, 1, 1);

    private readonly TestWorld _world = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Electricity_in_room_A_with_10_used_at_20_each_costs_200()
    {
        var room = await AddLetRoomAsync(("ELECTRICITY", 20));

        var bill = (await BillAsync(room, "ELECTRICITY", December, reading: 110, previous: 100)).Value;

        Assert.Equal(("Electricity", "A1", 10m, "kWh", 20m, 200m), (bill.Charge, bill.Unit, bill.Used, bill.UnitOfMeasure, bill.PricePerUnit, bill.Total));
    }

    [Theory]
    [InlineData("GARBAGE")]
    [InlineData("SEWER")]
    [InlineData("PARKING")]
    public async Task A_charge_without_a_meter_costs_its_set_price_once_a_month(string code)
    {
        var room = await AddLetRoomAsync((code, 300));

        var bill = (await BillAsync(room, code, new DateOnly(2027, 1, 20))).Value;

        Assert.Equal((January, null, null, 300m), (bill.Month, bill.Used, bill.PricePerUnit, bill.Total));
        Expect.Fails(await BillAsync(room, code, January), "utility_bill.already_billed");
        Assert.True((await BillAsync(room, code, December)).IsSuccess);
        Assert.True((await BillAsync(room, code, January.AddMonths(1))).IsSuccess);
        Expect.Invalid(await BillAsync(room, code, January.AddMonths(2)), "Month");
        Expect.Invalid(await BillAsync(room, code, November, reading: 5), "Reading");
    }

    [Fact]
    public async Task Each_bill_carries_on_from_the_last_reading()
    {
        var room = await AddRoomAsync("WATER", 150);
        await BillAsync(room, "WATER", November, reading: 40, previous: 32.5m);

        var next = (await BillAsync(room, "WATER", December, reading: 45.255m)).Value;

        Assert.Equal((40m, 5.255m, 788.25m), (next.PreviousReading, next.Used, next.Total));
        Expect.Invalid(await BillAsync(room, "WATER", January, reading: 45), "Reading");
        Expect.Invalid(await BillAsync(room, "WATER", January, reading: 60, previous: 50), "PreviousReading");
        Expect.Fails(await BillAsync(room, "WATER", November, reading: 60), "utility_bill.out_of_order");
        Assert.Equal(0, (await BillAsync(room, "WATER", January, reading: 45.255m)).Value.Total);
    }

    [Fact]
    public async Task The_first_bill_needs_both_readings_and_a_month_that_has_begun()
    {
        var room = await AddRoomAsync("WATER", 150);

        Expect.Invalid(await BillAsync(room, "WATER", December, reading: 10), "PreviousReading");
        Expect.Invalid(await BillAsync(room, "WATER", December), "Reading", "PreviousReading");
        Expect.Invalid(await BillAsync(room, "WATER", December, reading: 1.2345m, previous: -1), "Reading", "PreviousReading");
        Expect.Invalid(await BillAsync(room, "WATER", January.AddMonths(1), reading: 10, previous: 0), "Month");
        Expect.Invalid(await BillAsync(room, "WATER", month: null, reading: 10, previous: 0), "Month");
    }

    [Fact]
    public async Task A_replaced_meter_starts_from_its_own_first_reading()
    {
        var room = await AddRoomAsync("WATER", 100);
        await BillAsync(room, "WATER", December, reading: 990, previous: 980);

        Expect.Invalid(await BillAsync(room, "WATER", January, reading: 4, replaced: true), "PreviousReading");
        var bill = (await BillAsync(room, "WATER", January, reading: 4, previous: 1, replaced: true)).Value;

        Assert.Equal((3m, 300m), (bill.Used, bill.Total));
        Assert.Equal(2, (await BillAsync(room, "WATER", January, reading: 6)).Value.Used);
    }

    [Fact]
    public async Task An_empty_room_uses_the_list_price_at_the_start_of_the_month_and_keeps_it()
    {
        var room = await AddRoomAsync("WATER", 100);
        await SetPriceAsync(room, "WATER", 120, December.AddDays(14));

        var december = (await BillAsync(room, "WATER", December, reading: 10, previous: 0)).Value;
        var january = (await BillAsync(room, "WATER", January, reading: 20)).Value;
        await SetPriceAsync(room, "WATER", 500, new DateOnly(2026, 11, 15));

        Assert.Equal((1000m, 1200m), (december.Total, january.Total));
        Assert.Equal([1200m, 1000m], (await SearchAsync(new UtilityBillSearch())).Select(bill => bill.Total));
    }

    [Fact]
    public async Task A_wrong_bill_is_voided_counts_as_zero_and_is_entered_again()
    {
        var room = await AddRoomAsync("WATER", 100);
        var first = (await BillAsync(room, "WATER", November, reading: 10, previous: 0)).Value;
        var wrong = (await BillAsync(room, "WATER", December, reading: 200)).Value;

        Expect.Fails(await _world.UtilityBills.VoidAsync(first.Id, "Mistake", Cancellation), "utility_bill.has_later_bill");
        Expect.Invalid(await _world.UtilityBills.VoidAsync(wrong.Id, " ", Cancellation), "Reason");
        var voided = (await _world.UtilityBills.VoidAsync(wrong.Id, "Typed 200 instead of 20", Cancellation)).Value;
        Assert.Equal((19000m, 0m, "Typed 200 instead of 20"), (voided.Total, voided.AmountDue, voided.Voided?.Reason));
        Expect.Fails(await _world.UtilityBills.VoidAsync(wrong.Id, "Again", Cancellation), "utility_bill.already_voided");

        Assert.Equal(1000, (await BillAsync(room, "WATER", December, reading: 20)).Value.Total);
        Assert.Equal(2, (await SearchAsync(new UtilityBillSearch())).Count);
        Assert.Equal(3, (await SearchAsync(new UtilityBillSearch(IncludeVoided: true))).Count);
    }

    [Fact]
    public async Task A_voided_set_amount_can_be_billed_again()
    {
        var room = await AddLetRoomAsync(("GARBAGE", 300));
        var december = (await BillAsync(room, "GARBAGE", December)).Value;
        await BillAsync(room, "GARBAGE", January);

        Assert.True((await _world.UtilityBills.VoidAsync(december.Id, "Not collected", Cancellation)).IsSuccess);

        Assert.True((await BillAsync(room, "GARBAGE", December)).IsSuccess);
    }

    [Fact]
    public async Task Rent_unpriced_charges_and_retired_or_empty_rooms_are_refused()
    {
        var room = await AddRoomAsync("WATER", 100);

        Expect.Fails(await BillAsync(room, "ELECTRICITY", December, reading: 1, previous: 0), "utility_bill.no_price");
        await SetPriceAsync(room, "PARKING", 9000, November);
        Expect.Fails(await BillAsync(room, "PARKING", December), "utility_bill.room_is_empty");
        Expect.Invalid(await BillAsync(room, "BASE_RENT", December), "ChargeTypeId");
        Expect.Invalid(await BillAsync(room, "SECURITY_DEPOSIT", December), "ChargeTypeId");
        Expect.Fails(await BillAsync(Guid.NewGuid(), "WATER", December, reading: 1, previous: 0), "unit.not_found");

        await _world.Units.SetStatusAsync(room, OperationalStatus.Retired, Cancellation);
        Expect.Fails(await BillAsync(room, "WATER", December, reading: 1, previous: 0), "unit.retired");
    }

    [Fact]
    public async Task Beds_share_the_rooms_meter_but_each_tenant_has_their_own_set_amounts()
    {
        await _world.ChargeTypes.AddMissingDefaultsAsync(Cancellation);
        var room = (await _world.AddUnitAsync("HOSTEL_ROOM", LettingMode.BySpace)).Id;
        foreach (var (code, amount) in new[] { ("BASE_RENT", 6000m), ("WATER", 100m), ("GARBAGE", 50m) })
        {
            await SetPriceAsync(room, code, amount, November);
        }

        var bedA = (await _world.Units.AddSpaceAsync(room, "Bed A", Cancellation)).Value.Spaces.Single().Id;
        var bedB = (await _world.Units.AddSpaceAsync(room, "Bed B", Cancellation)).Value.Spaces.Single(space => space.Id != bedA).Id;
        var (first, second) = (await LetAsync(room, November, bedA), await LetAsync(room, November, bedB));

        var water = (await BillAsync(room, "WATER", December, reading: 4, previous: 0)).Value;
        Assert.Equal((400m, null), (water.Total, water.LeaseId));
        Expect.Invalid(await BillAsync(room, "WATER", December, reading: 5, lease: first), "LeaseId");

        Expect.Invalid(await BillAsync(room, "GARBAGE", December), "LeaseId");
        Assert.Equal((50m, first), ((await BillAsync(room, "GARBAGE", December, lease: first)).Value is { } bill ? (bill.Total, bill.LeaseId!.Value) : default));
        Assert.True((await BillAsync(room, "GARBAGE", December, lease: second)).IsSuccess);
        Expect.Fails(await BillAsync(room, "GARBAGE", December, lease: second), "utility_bill.already_billed");
    }

    [Fact]
    public async Task A_tenant_pays_the_price_in_their_lease_and_only_for_what_is_in_it()
    {
        var room = await AddLetRoomAsync(("WATER", 100));
        await SetPriceAsync(room, "WATER", 500, November.AddDays(1));
        await SetPriceAsync(room, "GARBAGE", 300, November);

        var bill = (await BillAsync(room, "WATER", December, reading: 10, previous: 0)).Value;

        Assert.Equal(1000, bill.Total);
        Assert.Equal(bill, Assert.Single(await SearchAsync(new UtilityBillSearch(LeaseId: bill.LeaseId))));
        Expect.Fails(await BillAsync(room, "GARBAGE", December), "utility_bill.not_in_lease");
    }

    [Fact]
    public async Task A_charge_paid_every_three_months_is_not_a_monthly_bill()
    {
        await _world.ChargeTypes.AddMissingDefaultsAsync(Cancellation);
        var room = (await _world.AddUnitAsync()).Id;
        await SetPriceAsync(room, "BASE_RENT", 15000, November);
        await SetPriceAsync(room, "PARKING", 9000, November, count: 3);
        await LetAsync(room, November);

        Expect.Fails(await BillAsync(room, "PARKING", December), "utility_bill.not_monthly");
    }

    [Fact]
    public async Task When_tenants_change_each_pays_for_their_own_usage()
    {
        var room = await AddLetRoomAsync(("WATER", 100));
        var first = (await _world.Leases.SearchAsync(new LeaseSearch(UnitId: room), new PageRequest(1, 1), Cancellation)).Items[0].Id;
        await BillAsync(room, "WATER", November, reading: 10, previous: 0);
        await _world.Leases.EndAsync(first, new EndLeaseRequest(December.AddDays(9)), Cancellation);
        var second = await LetAsync(room, December.AddDays(19));

        Expect.Invalid(await BillAsync(room, "WATER", December, reading: 14), "LeaseId");
        Expect.Invalid(await BillAsync(room, "WATER", December, reading: 14, lease: Guid.NewGuid()), "LeaseId");
        var leaving = (await BillAsync(room, "WATER", December, reading: 14, lease: first)).Value;

        // Two units were used while the room was empty and being cleaned. Nobody pays for those.
        Expect.Invalid(await BillAsync(room, "WATER", December, reading: 19, previous: 13, lease: second), "PreviousReading");
        var arriving = (await BillAsync(room, "WATER", December, reading: 19, previous: 16, lease: second)).Value;
        Assert.Equal((4m, first, 3m, second), (leaving.Used, leaving.LeaseId, arriving.Used, arriving.LeaseId));
        Expect.Invalid(await BillAsync(room, "WATER", January, reading: 30, previous: 25), "PreviousReading");
    }

    [Fact]
    public async Task Bills_can_be_listed_by_month_room_and_charge_and_never_by_another_organization()
    {
        var room = await AddLetRoomAsync(("WATER", 100), ("GARBAGE", 300));
        var water = (await BillAsync(room, "WATER", December, reading: 4, previous: 0)).Value;
        await BillAsync(room, "GARBAGE", December);
        await BillAsync(room, "GARBAGE", January);

        Assert.Equal(["Garbage collection", "Water"], (await SearchAsync(new UtilityBillSearch(Month: new DateOnly(2026, 12, 31)))).Select(bill => bill.Charge));
        Assert.Equal(water, Assert.Single(await SearchAsync(new UtilityBillSearch(water.PropertyId, room, ChargeTypeId: water.ChargeTypeId))));
        Assert.Empty(await SearchAsync(new UtilityBillSearch(UnitId: Guid.NewGuid())));

        _world.Organization.Id = 2;
        Assert.Empty(await SearchAsync(new UtilityBillSearch(IncludeVoided: true)));
        Expect.Fails(await _world.UtilityBills.VoidAsync(water.Id, "Mistake", Cancellation), "utility_bill.not_found");
    }

    /// <summary>A room rented since November, with these charges in the lease.</summary>
    private async Task<Guid> AddLetRoomAsync(params (string Code, decimal Price)[] charges)
    {
        await _world.ChargeTypes.AddMissingDefaultsAsync(Cancellation);
        var room = (await _world.AddUnitAsync()).Id;
        foreach (var (code, price) in charges.Prepend(("BASE_RENT", 15000)))
        {
            await SetPriceAsync(room, code, price, November);
        }

        await LetAsync(room, November);
        return room;
    }

    private async Task<Guid> LetAsync(Guid room, DateOnly from, Guid? bed = null)
    {
        var tenant = await _world.AddPersonAsync(roles: PartyRole.Tenant);
        var draft = await _world.Leases.CreateAsync(new LeaseRequest { Units = [new(room, bed)], TenantIds = [tenant.Id], StartsOn = from, DueDay = 5 }, Cancellation);
        return (await _world.Leases.MarkSignedAsync(draft.Value.Id, null, Cancellation)).Value.Id;
    }

    /// <summary>An empty room.</summary>
    private async Task<Guid> AddRoomAsync(string code, decimal price)
    {
        await _world.ChargeTypes.AddMissingDefaultsAsync(Cancellation);
        var room = await _world.AddUnitAsync();
        await SetPriceAsync(room.Id, code, price, November);
        return room.Id;
    }

    private async Task<Guid> GetChargeIdAsync(string code) =>
        (await _world.ChargeTypes.ListAsync(Cancellation)).Single(charge => charge.Code == code).Id;

    private async Task SetPriceAsync(Guid room, string code, decimal amount, DateOnly from, int count = 1) =>
        Assert.True((await _world.Prices.SetForUnitAsync(
            room,
            new ListPriceRequest { ChargeTypeId = await GetChargeIdAsync(code), Amount = amount, IntervalCount = count, IntervalUnit = IntervalUnit.Month, EffectiveFrom = from },
            Cancellation)).IsSuccess);

    private async Task<Result<UtilityBillResponse>> BillAsync(
        Guid room, string code, DateOnly? month, decimal? reading = null, decimal? previous = null, bool replaced = false, Guid? lease = null) =>
        await _world.UtilityBills.CreateAsync(
            room,
            new UtilityBillRequest { ChargeTypeId = await GetChargeIdAsync(code), Month = month, Reading = reading, PreviousReading = previous, MeterReplaced = replaced, LeaseId = lease },
            Cancellation);

    private async Task<IReadOnlyList<UtilityBillResponse>> SearchAsync(UtilityBillSearch search) =>
        (await _world.UtilityBills.SearchAsync(search, new PageRequest(1, 50), Cancellation)).Items;
}
