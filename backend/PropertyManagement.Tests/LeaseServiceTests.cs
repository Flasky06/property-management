using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Tests;

/// <summary>Today is 15 January 2027.</summary>
public sealed class LeaseServiceTests
{
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly February = new(2027, 2, 1);

    private readonly TestWorld _world = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_lease_takes_its_charges_from_the_price_list_and_signing_fixes_them()
    {
        var room = await AddRoomAsync(rent: 15000, ("SECURITY_DEPOSIT", 15000), ("GARBAGE", 300), ("WATER", 150), ("PARKING", 0));
        var tenant = await AddTenantAsync("Jane");

        var draft = (await _world.Leases.CreateAsync(Request(room, tenant), Cancellation)).Value;
        Assert.Equal((LeaseStatus.Draft, null, "KES"), (draft.Status, draft.Number, draft.CurrencyCode));
        Assert.Equal(
            [("Rent", 15000m, 1, null), ("Security deposit", 15000m, null, null), ("Garbage collection", 300m, 1, null), ("Water", 150m, null, "m³")],
            draft.Terms.Charges.Select(charge => (charge.Name, charge.Amount, charge.EveryMonths, charge.UnitOfMeasure)));

        var signed = (await _world.Leases.MarkSignedAsync(draft.Id, January, Cancellation)).Value;
        await SetPriceAsync(room, "BASE_RENT", 99000, January.AddDays(1));
        await _world.Units.UpdateAsync(room, new UnitRequest { UnitCategoryId = (await _world.Units.GetAsync(room, Cancellation)).Value.UnitCategoryId, UnitNumber = "Renamed" }, Cancellation);

        Assert.Equal((LeaseStatus.Active, "LSE-00001", January), (signed.Status, signed.Number, signed.SignedOn));
        var later = (await _world.Leases.GetAsync(draft.Id, Cancellation)).Value;
        Assert.Equal((15000m, "A1", "Test Jane"), (Rent(later), later.Units[0].Name, later.Terms.Tenants[0].Name));
        Expect.Fails(await _world.Leases.UpdateAsync(draft.Id, Request(room, tenant), Cancellation), "lease.already_signed");
        Expect.Fails(await _world.Leases.MarkSignedAsync(draft.Id, null, Cancellation), "lease.already_signed");
    }

    [Fact]
    public async Task A_draft_can_be_changed_freely_with_its_own_charges_and_currency()
    {
        var room = await AddRoomAsync(rent: 15000);
        var tenant = await AddTenantAsync();
        var draft = (await _world.Leases.CreateAsync(Request(room, tenant), Cancellation)).Value;

        var changed = (await _world.Leases.UpdateAsync(
            draft.Id,
            Request(room, tenant) with { CurrencyCode = "usd", StartsOn = February, DueDay = 1, Charges = [new(await ChargeAsync("BASE_RENT"), 900, 3)] },
            Cancellation)).Value;

        Assert.Equal((draft.Id, "USD", February, 1, 900m, 3), (changed.Id, changed.CurrencyCode, changed.StartsOn, changed.Terms.DueDay, Rent(changed), changed.Terms.Charges.Single().EveryMonths));
        Expect.Invalid(await _world.Leases.UpdateAsync(draft.Id, Request(room, tenant) with { CurrencyCode = "USD" }, Cancellation), "CurrencyCode");
    }

    [Fact]
    public async Task Everything_missing_or_wrong_is_named()
    {
        var room = await AddRoomAsync(rent: 15000);
        var tenant = await AddTenantAsync();
        var notATenant = (await _world.AddPersonAsync("Guest")).Id;
        var (rent, deposit, water) = (await ChargeAsync("BASE_RENT"), await ChargeAsync("SECURITY_DEPOSIT"), await ChargeAsync("WATER"));

        Expect.Invalid(await _world.Leases.CreateAsync(new LeaseRequest(), Cancellation), "Units", "StartsOn", "TenantIds", "DueDay");
        Expect.Invalid(await CreateAsync(Request(room, tenant) with { TenantIds = [tenant, notATenant], DueDay = 31, EndsOn = January.AddDays(-1) }), "TenantIds", "DueDay", "EndsOn");
        Expect.Invalid(await CreateAsync(Request(room, tenant) with { Units = [new(room), new(Guid.NewGuid())] }), "Units[1].UnitId");
        Expect.Invalid(await CreateAsync(Request(room, tenant) with { Units = [new(room, Guid.NewGuid())] }), "Units[0].UnitSpaceId");
        Expect.Invalid(await CreateAsync(Request(room, tenant) with { Charges = [] }), "Charges");
        Expect.Invalid(
            await CreateAsync(Request(room, tenant) with { Charges = [new(rent, 0), new(deposit, 5, 1), new(water, -1, 1)] }),
            "Charges[0].Amount", "Charges[0].EveryMonths", "Charges[1].EveryMonths", "Charges[2].Amount", "Charges[2].EveryMonths");
        Expect.Invalid(
            await CreateAsync(Request(room, tenant) with { LatePenalty = new(AdjustmentKind.Percentage, 101, -1), RentIncrease = new(null, 0, January, 0) }),
            "LatePenalty.Value", "LatePenalty.GraceDays", "RentIncrease.Kind", "RentIncrease.Value", "RentIncrease.NextOn", "RentIncrease.EveryMonths");
        Expect.Invalid(await CreateAsync(Request(room, tenant) with { StartsOn = new DateOnly(2020, 1, 1) }), "Charges");
    }

    [Fact]
    public async Task A_room_cannot_be_let_twice_and_is_free_the_day_after_the_tenant_leaves()
    {
        var room = await AddRoomAsync(rent: 15000);
        var first = await SignAsync(Request(room, await AddTenantAsync("First")));
        var next = (await CreateAsync(Request(room, await AddTenantAsync("Next")) with { StartsOn = February })).Value;

        Expect.Fails(await _world.Leases.MarkSignedAsync(next.Id, null, Cancellation), "lease.room_taken");
        await _world.Leases.EndAsync(first.Id, new EndLeaseRequest(February), Cancellation);
        Expect.Fails(await _world.Leases.MarkSignedAsync(next.Id, null, Cancellation), "lease.room_taken");
        await _world.Leases.EndAsync(first.Id, new EndLeaseRequest(February.AddDays(-1), "Moving to another town"), Cancellation);

        var signed = (await _world.Leases.MarkSignedAsync(next.Id, null, Cancellation)).Value;
        Assert.Equal((LeaseStatus.Upcoming, "LSE-00002"), (signed.Status, signed.Number));
        Expect.Fails(await _world.Leases.ContinueAsync(first.Id, Cancellation), "lease.room_taken");
        Expect.Fails(await _world.Leases.EndAsync(first.Id, new EndLeaseRequest(February.AddDays(5)), Cancellation), "lease.room_taken");
        Assert.Equal(February.AddDays(-1), (await _world.Leases.GetAsync(first.Id, Cancellation)).Value.LastDay);
    }

    [Fact]
    public async Task A_tenant_who_gave_notice_can_stay_but_a_lease_that_has_ended_is_closed()
    {
        var lease = await SignAsync(Request(await AddRoomAsync(rent: 15000), await AddTenantAsync()));

        Expect.Fails(await _world.Leases.ContinueAsync(lease.Id, Cancellation), "lease.not_ending");
        Expect.Invalid(await _world.Leases.EndAsync(lease.Id, new EndLeaseRequest(January.AddDays(-1)), Cancellation), "LastDay");
        await _world.Leases.EndAsync(lease.Id, new EndLeaseRequest(February, "Notice"), Cancellation);
        var staying = (await _world.Leases.ContinueAsync(lease.Id, Cancellation)).Value;
        Assert.Equal((LeaseStatus.Active, null, null), (staying.Status, staying.LastDay, staying.EndReason));

        var ended = (await _world.Leases.EndAsync(lease.Id, new EndLeaseRequest(January.AddDays(9), "Moved out"), Cancellation)).Value;
        Assert.Equal((LeaseStatus.Ended, "Moved out"), (ended.Status, ended.EndReason));
        Expect.Fails(await _world.Leases.ContinueAsync(lease.Id, Cancellation), "lease.has_ended");
        Expect.Fails(await _world.Leases.EndAsync(lease.Id, new EndLeaseRequest(February), Cancellation), "lease.has_ended");
    }

    [Fact]
    public async Task A_tenant_who_stays_past_the_agreed_end_keeps_the_room_until_the_lease_is_ended()
    {
        var room = await AddRoomAsync(rent: 15000);
        var lease = await SignAsync(Request(room, await AddTenantAsync()) with { StartsOn = January, EndsOn = January.AddDays(9) });

        Assert.Equal((LeaseStatus.Active, true), (lease.Status, lease.IsPastEndDate));
        var next = (await CreateAsync(Request(room, await AddTenantAsync("Next")) with { StartsOn = TestWorld.Today })).Value;
        Expect.Fails(await _world.Leases.MarkSignedAsync(next.Id, null, Cancellation), "lease.room_taken");
    }

    [Fact]
    public async Task Beds_in_one_room_are_let_separately()
    {
        await _world.ChargeTypes.AddMissingDefaultsAsync(Cancellation);
        var room = (await _world.AddUnitAsync("HOSTEL_ROOM", LettingMode.BySpace)).Id;
        var bedA = (await _world.Units.AddSpaceAsync(room, "Bed A", Cancellation)).Value.Spaces.Single().Id;
        var bedB = (await _world.Units.AddSpaceAsync(room, "Bed B", Cancellation)).Value.Spaces.Single(space => space.Id != bedA).Id;
        await SetPriceAsync(room, "BASE_RENT", 6000, January);
        var (first, second) = (await AddTenantAsync("First"), await AddTenantAsync("Second"));

        Expect.Invalid(await CreateAsync(Request(room, first)), "Units[0].UnitSpaceId");
        var lease = await SignAsync(Request(room, first) with { Units = [new(room, bedA)] });
        Assert.Equal("A1 / Bed A", lease.Units[0].Name);
        var same = (await CreateAsync(Request(room, second) with { Units = [new(room, bedA)] })).Value;
        Expect.Fails(await _world.Leases.MarkSignedAsync(same.Id, null, Cancellation), "lease.room_taken");
        Expect.Fails(await _world.Units.SetSpaceStatusAsync(room, bedA, OperationalStatus.Retired, Cancellation), "unit_space.has_open_lease");

        var before = (await _world.Occupancy.GetAsync(lease.PropertyId, null, Cancellation)).Value;
        await SignAsync(Request(room, second) with { Units = [new(room, bedB)] });
        var after = (await _world.Occupancy.GetAsync(lease.PropertyId, null, Cancellation)).Value;
        Assert.Equal((1, 1, 2, 0), (before.Occupied, before.Empty, after.Occupied, after.Empty));
    }

    [Fact]
    public async Task A_company_can_rent_several_shops_by_area_and_pay_every_three_months()
    {
        await _world.ChargeTypes.AddMissingDefaultsAsync(Cancellation);
        var rentCharge = await ChargeAsync("BASE_RENT");
        await _world.ChargeTypes.UpdateAsync(rentCharge, new ChargeTypeRequest { Name = "Rent", BillingTiming = BillingTiming.Advance, Calculation = ChargeCalculation.PerArea }, Cancellation);
        var category = await _world.AddCategoryAsync((await _world.AddPropertyAsync()).Id, "SHOP");
        var shops = new List<Guid>();
        foreach (var (name, area) in new[] { ("Shop 1", 20.5m), ("Shop 2", 30m) })
        {
            shops.Add((await _world.Units.CreateAsync(category.PropertyId, new UnitRequest { UnitCategoryId = category.Id, UnitNumber = name, AreaSqm = area }, Cancellation)).Value.Id);
            await SetPriceAsync(shops[^1], "BASE_RENT", 300, January, count: 3);
            await SetPriceAsync(shops[^1], "WATER", 150, January);
        }

        var company = (await _world.AddCompanyAsync(roles: PartyRole.Tenant)).Id;
        var request = Request(shops[0], company) with { Units = [new(shops[0]), new(shops[1])] };

        var lease = await SignAsync(request);
        Assert.Equal([("Rent", 15150m, 3), ("Water", 150m, null)], lease.Terms.Charges.Select(charge => (charge.Name, charge.Amount, charge.EveryMonths)));
        Assert.Equal(["Shop 1", "Shop 2"], lease.Units.Select(unit => unit.Name));

        await SetPriceAsync(shops[1], "WATER", 175, January.AddDays(1));
        Expect.Invalid(await CreateAsync(request with { StartsOn = January.AddDays(1) }), "Charges");
        Expect.Invalid(await CreateAsync(request with { Units = [new(shops[0]), new(shops[0])] }), "Units");
    }

    [Fact]
    public async Task Rooms_in_one_lease_must_be_in_one_property()
    {
        var room = await AddRoomAsync(rent: 15000);
        var elsewhere = await _world.AddUnitAsync(await _world.AddCategoryAsync((await _world.AddPropertyAsync("P2")).Id));

        Expect.Invalid(await CreateAsync(Request(room, await AddTenantAsync()) with { Units = [new(room), new(elsewhere.Id)] }), "Units[1].UnitId");
    }

    [Fact]
    public async Task A_renewal_adds_a_version_and_keeps_the_old_one()
    {
        var room = await AddRoomAsync(rent: 15000);
        var (jane, sister) = (await AddTenantAsync("Jane"), await AddTenantAsync("Sister"));
        var lease = await SignAsync(Request(room, jane) with { EndsOn = February.AddDays(-1) });
        var renewal = new LeaseChangeRequest
        {
            EffectiveFrom = February, Reason = "Renewed for a year", TenantIds = [jane, sister], DueDay = 10, EndsOn = new DateOnly(2028, 1, 31), Charges = [new(await ChargeAsync("BASE_RENT"), 16000, 1)],
        };

        Expect.Invalid(await _world.Leases.ChangeAsync(lease.Id, new LeaseChangeRequest(), Cancellation), "EffectiveFrom", "Reason", "Charges", "TenantIds", "DueDay");
        Expect.Invalid(await _world.Leases.ChangeAsync(lease.Id, renewal with { EffectiveFrom = January }, Cancellation), "EffectiveFrom");
        Expect.Invalid(await _world.Leases.ChangeAsync(lease.Id, renewal with { EffectiveFrom = new DateOnly(2026, 12, 31) }, Cancellation), "EffectiveFrom");
        var renewed = (await _world.Leases.ChangeAsync(lease.Id, renewal, Cancellation)).Value;

        Assert.Equal((15000m, 1), (Rent(renewed), renewed.Terms.Version));
        Assert.Equal([(2, "Renewed for a year", 16000m), (1, null, 15000m)], renewed.History.Select(terms => (terms.Version, terms.Reason, terms.Charges[0].Amount)));
        _world.Organization.Today = February;
        var today = (await _world.Leases.GetAsync(lease.Id, Cancellation)).Value;
        Assert.Equal((16000m, 10, 2, false), (Rent(today), today.Terms.DueDay, today.Terms.Tenants.Count, today.IsPastEndDate));
        Expect.Fails(await _world.Leases.VoidChangeAsync(lease.Id, "Mistake", Cancellation), "lease.no_change_to_void");
    }

    [Fact]
    public async Task A_change_that_has_not_started_can_be_voided()
    {
        var tenant = await AddTenantAsync();
        var lease = await SignAsync(Request(await AddRoomAsync(rent: 15000), tenant));
        Expect.Fails(await _world.Leases.VoidChangeAsync(lease.Id, "Mistake", Cancellation), "lease.no_change_to_void");
        await _world.Leases.ChangeAsync(
            lease.Id,
            new LeaseChangeRequest { EffectiveFrom = February, Reason = "New rent", TenantIds = [tenant], DueDay = 5, Charges = [new(await ChargeAsync("BASE_RENT"), 1, 1)] },
            Cancellation);

        Expect.Invalid(await _world.Leases.VoidChangeAsync(lease.Id, null, Cancellation), "Reason");
        var voided = (await _world.Leases.VoidChangeAsync(lease.Id, "Typed 1 instead of 16000", Cancellation)).Value;

        Assert.Equal((2, "Typed 1 instead of 16000"), (voided.History.Count, voided.History[0].Voided?.Reason));
        _world.Organization.Today = February;
        Assert.Equal(15000, Rent((await _world.Leases.GetAsync(lease.Id, Cancellation)).Value));
    }

    [Fact]
    public async Task Rent_goes_up_only_when_the_increase_is_approved_and_yearly_percentages_add_up()
    {
        var lease = await SignAsync(Request(await AddRoomAsync(rent: 10000), await AddTenantAsync()) with { RentIncrease = new(AdjustmentKind.Percentage, 5, February, 12) });
        Assert.Equal(new NextRentIncreaseResponse(February, 10000, 10500), lease.NextRentIncrease);

        _world.Organization.Today = February.AddDays(-1);
        var approved = await DecideAsync(lease.Id, approve: true);
        Assert.Equal("Rent increase of 5% approved", approved.History[0].Reason);
        Assert.Equal(new NextRentIncreaseResponse(February.AddYears(1), 10500, 11025), approved.NextRentIncrease);
        Expect.Fails(await _world.Leases.DecideRentIncreaseAsync(lease.Id, new RentIncreaseDecision { Approve = true }, Cancellation), "lease.rent_increase_too_early");

        _world.Organization.Today = February.AddYears(1);
        var second = await DecideAsync(lease.Id, approve: true);
        Assert.Equal((11025m, 3), (Rent(second), second.History.Count));

        _world.Organization.Today = February.AddYears(2);
        var declined = await DecideAsync(lease.Id, approve: false, note: "Good tenant");
        Assert.Equal((11025m, "Rent increase of 5% declined: Good tenant", February.AddYears(3)), (Rent(declined), declined.History[0].Reason, declined.NextRentIncrease?.On));
    }

    [Fact]
    public async Task An_increase_approved_late_starts_next_month_and_the_next_one_keeps_its_date()
    {
        var lease = await SignAsync(Request(await AddRoomAsync(rent: 10000), await AddTenantAsync()) with { RentIncrease = new(AdjustmentKind.Amount, 750, new DateOnly(2027, 1, 10), 12) });

        var late = await DecideAsync(lease.Id, approve: true);

        Assert.Equal((10000m, February, 10750m, new DateOnly(2028, 1, 10)), (Rent(late), late.History[0].EffectiveFrom, late.History[0].Charges[0].Amount, late.NextRentIncrease?.On));
        Assert.Equal("Rent increase of 750 KES approved", late.History[0].Reason);
        var fixedRent = await SignAsync(Request(await AddRoomAsync(rent: 1, property: "P2"), await AddTenantAsync()));
        Expect.Fails(await _world.Leases.DecideRentIncreaseAsync(fixedRent.Id, new RentIncreaseDecision { Approve = true }, Cancellation), "lease.no_rent_increase");
    }

    [Fact]
    public async Task A_lease_entered_by_mistake_is_voided_and_frees_the_room()
    {
        var room = await AddRoomAsync(rent: 15000, ("GARBAGE", 300));
        var lease = await SignAsync(Request(room, await AddTenantAsync("Wrong")));
        var bill = (await _world.UtilityBills.CreateAsync(room, new UtilityBillRequest { ChargeTypeId = await ChargeAsync("GARBAGE"), Month = January }, Cancellation)).Value;

        Expect.Fails(await _world.Leases.VoidAsync(lease.Id, "Wrong tenant", Cancellation), "lease.has_bills");
        await _world.UtilityBills.VoidAsync(bill.Id, "Wrong tenant", Cancellation);
        Expect.Invalid(await _world.Leases.VoidAsync(lease.Id, "", Cancellation), "Reason");
        Assert.Equal(LeaseStatus.Void, (await _world.Leases.VoidAsync(lease.Id, "Wrong tenant", Cancellation)).Value.Status);
        Expect.Fails(await _world.Leases.VoidAsync(lease.Id, "Again", Cancellation), "lease.already_voided");
        Expect.Fails(await _world.Leases.EndAsync(lease.Id, new EndLeaseRequest(February), Cancellation), "lease.already_voided");

        Assert.Equal("LSE-00002", (await SignAsync(Request(room, await AddTenantAsync("Right")))).Number);
        Assert.Single(await SearchAsync(new LeaseSearch(UnitId: room)));
        Assert.Equal(2, (await SearchAsync(new LeaseSearch(UnitId: room, IncludeVoided: true))).Count);
        Assert.Equal(["Test Wrong"], (await SearchAsync(new LeaseSearch(Status: LeaseStatus.Void))).Single().Tenants);
    }

    [Fact]
    public async Task Terms_cannot_change_in_a_month_that_was_billed_and_a_lease_cannot_end_before_one()
    {
        var room = await AddRoomAsync(rent: 15000, ("GARBAGE", 300));
        var tenant = await AddTenantAsync();
        var lease = await SignAsync(Request(room, tenant));
        await _world.UtilityBills.CreateAsync(room, new UtilityBillRequest { ChargeTypeId = await ChargeAsync("GARBAGE"), Month = February }, Cancellation);
        var change = new LeaseChangeRequest { EffectiveFrom = February, Reason = "New rent", TenantIds = [tenant], DueDay = 5, Charges = [new(await ChargeAsync("BASE_RENT"), 1, 1)] };

        Expect.Fails(await _world.Leases.ChangeAsync(lease.Id, change, Cancellation), "lease.already_billed");
        Expect.Fails(await _world.Leases.EndAsync(lease.Id, new EndLeaseRequest(January.AddDays(30)), Cancellation), "lease.billed_after_last_day");
        Assert.True((await _world.Leases.ChangeAsync(lease.Id, change with { EffectiveFrom = February.AddDays(1) }, Cancellation)).IsSuccess);
        Assert.True((await _world.Leases.EndAsync(lease.Id, new EndLeaseRequest(February), Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task A_draft_is_checked_again_when_it_is_signed()
    {
        var room = await AddRoomAsync(rent: 15000);
        var tenant = await AddTenantAsync();
        var draft = (await CreateAsync(Request(room, tenant))).Value;
        await _world.Parties.ArchiveAsync(tenant, Cancellation);
        await _world.Units.SetStatusAsync(room, OperationalStatus.Retired, Cancellation);

        Expect.Invalid(await _world.Leases.MarkSignedAsync(draft.Id, TestWorld.Today.AddDays(1), Cancellation), "TenantIds", "Units[0].UnitId", "SignedOn");
        Assert.Equal(LeaseStatus.Draft, (await _world.Leases.GetAsync(draft.Id, Cancellation)).Value.Status);
    }

    [Fact]
    public async Task People_rooms_and_properties_in_an_open_lease_are_protected_until_it_ends()
    {
        var room = await AddRoomAsync(rent: 15000);
        var tenant = await AddTenantAsync();
        var lease = await SignAsync(Request(room, tenant));

        Expect.Fails(await _world.Parties.ArchiveAsync(tenant, Cancellation), "party.has_open_lease");
        Expect.Fails(await _world.Parties.VoidRoleAsync(tenant, PartyRole.Tenant, "Left", Cancellation), "party.role_in_use");
        Expect.Fails(await _world.Units.SetStatusAsync(room, OperationalStatus.Retired, Cancellation), "unit.has_open_lease");
        Expect.Fails(await _world.Properties.ArchiveAsync(lease.PropertyId, Cancellation), "property.has_open_lease");

        await _world.Leases.EndAsync(lease.Id, new EndLeaseRequest(TestWorld.Today.AddDays(-1)), Cancellation);
        Assert.True((await _world.Parties.ArchiveAsync(tenant, Cancellation)).IsSuccess);
        Assert.True((await _world.Units.SetStatusAsync(room, OperationalStatus.Retired, Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task Occupancy_shows_who_is_in_each_room_on_any_day_by_the_clients_own_room_names()
    {
        var category = await _world.AddCategoryAsync((await _world.AddPropertyAsync()).Id);
        const string LongName = "Mango House, upstairs, the one facing the garden";
        var (mango, _) = ((await _world.AddUnitAsync(category, LongName)).Id, await _world.AddUnitAsync(category, "Shop 3"));
        await _world.ChargeTypes.AddMissingDefaultsAsync(Cancellation);
        await SetPriceAsync(mango, "BASE_RENT", 15000, January);
        var lease = await SignAsync(Request(mango, await AddTenantAsync("Jane")));
        await _world.Leases.EndAsync(lease.Id, new EndLeaseRequest(February), Cancellation);

        var today = (await _world.Occupancy.GetAsync(category.PropertyId, null, Cancellation)).Value;
        Assert.Equal((1, 1), (today.Occupied, today.Empty));
        Assert.Equal([(LongName, true, "LSE-00001", February), ("Shop 3", false, null, null)], today.Rooms.Select(room => (room.Name, room.IsOccupied, room.LeaseNumber, room.LastDay)));
        Assert.Equal(["Test Jane"], today.Rooms[0].Tenants);
        Assert.Equal(2, (await _world.Occupancy.GetAsync(category.PropertyId, February.AddDays(1), Cancellation)).Value.Empty);
        Expect.Fails(await _world.Occupancy.GetAsync(Guid.NewGuid(), null, Cancellation), "property.not_found");
    }

    [Fact]
    public async Task Leases_are_found_by_room_tenant_and_status_and_never_by_another_organization()
    {
        var room = await AddRoomAsync(rent: 15000);
        var (first, second) = (await AddTenantAsync("First"), await AddTenantAsync("Second"));
        var lease = await SignAsync(Request(room, first));
        await _world.Leases.EndAsync(lease.Id, new EndLeaseRequest(TestWorld.Today.AddDays(-1)), Cancellation);
        await SignAsync(Request(room, second) with { StartsOn = TestWorld.Today });

        Assert.Equal(["Test Second", "Test First"], (await SearchAsync(new LeaseSearch(UnitId: room))).Select(found => found.Tenants.Single()));
        Assert.Equal(LeaseStatus.Ended, (await SearchAsync(new LeaseSearch(TenantId: first))).Single().Status);
        Assert.Equal(["Test Second"], (await SearchAsync(new LeaseSearch(lease.PropertyId, Status: LeaseStatus.Active))).Single().Tenants);

        _world.Organization.Id = 2;
        Assert.Empty(await SearchAsync(new LeaseSearch(IncludeVoided: true)));
        Expect.Fails(await _world.Leases.GetAsync(lease.Id, Cancellation), "lease.not_found");
        Expect.Fails(await _world.Leases.EndAsync(lease.Id, new EndLeaseRequest(February), Cancellation), "lease.not_found");
    }

    private static LeaseRequest Request(Guid room, Guid tenant) => new() { Units = [new(room)], TenantIds = [tenant], StartsOn = January, DueDay = 5 };

    private static decimal Rent(LeaseResponse lease) => lease.Terms.Charges.Single(charge => charge.Category == ChargeCategory.BaseRent).Amount;

    private Task<Result<LeaseResponse>> CreateAsync(LeaseRequest request) => _world.Leases.CreateAsync(request, Cancellation);

    private async Task<LeaseResponse> SignAsync(LeaseRequest request) =>
        (await _world.Leases.MarkSignedAsync((await CreateAsync(request)).Value.Id, null, Cancellation)).Value;

    private async Task<LeaseResponse> DecideAsync(Guid lease, bool approve, string? note = null) =>
        (await _world.Leases.DecideRentIncreaseAsync(lease, new RentIncreaseDecision { Approve = approve, Note = note }, Cancellation)).Value;

    private async Task<IReadOnlyList<LeaseSummary>> SearchAsync(LeaseSearch search) =>
        (await _world.Leases.SearchAsync(search, new PageRequest(1, 50), Cancellation)).Items;

    private async Task<Guid> AddTenantAsync(string name = "Tenant") => (await _world.AddPersonAsync(name, PartyRole.Tenant)).Id;

    private async Task<Guid> ChargeAsync(string code) => (await _world.ChargeTypes.ListAsync(Cancellation)).Single(charge => charge.Code == code).Id;

    private Task<Guid> AddRoomAsync(decimal rent, params (string Code, decimal Amount)[] charges) => AddRoomAsync(rent, "P1", charges);

    private async Task<Guid> AddRoomAsync(decimal rent, string property, params (string Code, decimal Amount)[] charges)
    {
        await _world.ChargeTypes.AddMissingDefaultsAsync(Cancellation);
        var room = (await _world.AddUnitAsync(await _world.AddCategoryAsync((await _world.AddPropertyAsync(property)).Id))).Id;
        foreach (var (code, amount) in charges.Prepend(("BASE_RENT", rent)))
        {
            await SetPriceAsync(room, code, amount, January);
        }

        return room;
    }

    private async Task SetPriceAsync(Guid room, string code, decimal amount, DateOnly from, int count = 1)
    {
        var isRepeated = code is not ("SECURITY_DEPOSIT" or "WATER");
        Assert.True((await _world.Prices.SetForUnitAsync(
            room,
            new ListPriceRequest { ChargeTypeId = await ChargeAsync(code), Amount = amount, IntervalCount = isRepeated ? count : null, IntervalUnit = isRepeated ? IntervalUnit.Month : null, EffectiveFrom = from },
            Cancellation)).IsSuccess);
    }
}
