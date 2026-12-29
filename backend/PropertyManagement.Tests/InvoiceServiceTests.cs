using PropertyManagement.Entities;
using PropertyManagement.Models;
using static PropertyManagement.Tests.RentWorld;

namespace PropertyManagement.Tests;

/// <summary>Today is 15 January 2027.</summary>
public sealed class InvoiceServiceTests
{
    private readonly RentWorld _rent = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_invoice_has_this_months_rent_and_set_amounts_and_last_months_water_but_no_deposit()
    {
        var lease = await _rent.LetAsync(December, charges: [("SECURITY_DEPOSIT", 15000, null), ("GARBAGE", 300, 1), ("WATER", 150, null)]);
        await _rent.BillAsync(lease, "WATER", December, reading: 45.5m, previous: 40);
        await _rent.BillAsync(lease, "WATER", January, reading: 50);

        var invoice = (await _rent.InvoiceAsync(lease, new DateOnly(2027, 1, 20))).Value;

        Assert.Equal(
            [("Rent", January, 15000m), ("Garbage collection", January, 300m), ("Water", December, 825m)],
            invoice.Lines.Select(line => (line.Charge, line.FirstDay, line.Amount)));
        Assert.Equal((5.5m, "m³", 150m, "A1"), (invoice.Lines[2].Used, invoice.Lines[2].UnitOfMeasure, invoice.Lines[2].PricePerUnit, invoice.Lines[2].Room));
        Assert.Equal(("INV-00001", "LSE-00001", January, new DateOnly(2027, 1, 5), 16125m, 16125m), (invoice.Number, invoice.LeaseNumber, invoice.Month, invoice.DueOn, invoice.Total, invoice.Left));
        Assert.Equal((InvoiceStatus.Overdue, "Test Jane", "KES"), (invoice.Status, invoice.Tenants.Single(), invoice.CurrencyCode));
        Assert.Equal(675, (await _rent.InvoiceAsync(lease, February)).Value.Lines.Single(line => line.Charge == "Water").Amount);
    }

    [Theory]
    [InlineData(false, 10645.16, 9677.42)]
    [InlineData(true, 15000, 15000)]
    public async Task A_part_month_is_charged_by_the_day_or_in_full_as_the_lease_says(bool inFull, decimal firstMonth, decimal lastMonth)
    {
        var movedIn = new DateOnly(2026, 12, 10);
        var lease = await _rent.LetAsync(movedIn, inFull: inFull);
        await _rent.EndAsync(lease, new DateOnly(2027, 1, 20));

        var (first, last) = ((await _rent.InvoiceAsync(lease, December)).Value, (await _rent.InvoiceAsync(lease, January)).Value);

        Assert.Equal((firstMonth, lastMonth), (first.Total, last.Total));
        Assert.Equal((movedIn, new DateOnly(2026, 12, 31), movedIn), (first.Lines[0].FirstDay, first.Lines[0].LastDay, first.DueOn));
        Assert.Equal((January, new DateOnly(2027, 1, 20)), (last.Lines[0].FirstDay, last.Lines[0].LastDay));
        Expect.Fails(await _rent.InvoiceAsync(lease, February), "invoice.nothing_to_charge");
    }

    [Fact]
    public async Task Rent_for_three_months_is_invoiced_once_every_three_months()
    {
        var lease = await _rent.LetAsync(new DateOnly(2026, 11, 10), charges: [("BASE_RENT", 9000, 3)]);

        var first = (await _rent.InvoiceAsync(lease, November)).Value;

        // 21 of 30 days in November, then two full months, at 3,000 a month.
        Assert.Equal((8100m, new DateOnly(2027, 1, 31)), (first.Total, first.Lines.Single().LastDay));
        Expect.Fails(await _rent.InvoiceAsync(lease, December), "invoice.nothing_to_charge");
        Expect.Fails(await _rent.InvoiceAsync(lease, January), "invoice.nothing_to_charge");
        Assert.Equal((9000m, new DateOnly(2027, 4, 30)), (await _rent.InvoiceAsync(lease, February)).Value is { } next ? (next.Total, next.Lines.Single().LastDay) : default);
    }

    [Fact]
    public async Task A_charge_paid_afterwards_is_on_the_next_months_invoice_even_when_the_tenant_has_left()
    {
        var lease = await _rent.LetAsync(November, charges: [("MAINTENANCE", 600, 1)]);
        await _rent.EndAsync(lease, new DateOnly(2026, 12, 31));

        Assert.Equal(["Rent"], (await _rent.InvoiceAsync(lease, November)).Value.Lines.Select(line => line.Charge));
        Assert.Equal([("Rent", December), ("Maintenance", November)], (await _rent.InvoiceAsync(lease, December)).Value.Lines.Select(line => (line.Charge, line.FirstDay)));
        Assert.Equal([("Maintenance", December)], (await _rent.InvoiceAsync(lease, January)).Value.Lines.Select(line => (line.Charge, line.FirstDay)));
    }

    [Fact]
    public async Task A_new_rent_in_the_middle_of_a_month_gives_a_line_for_each_price()
    {
        var lease = await _rent.LetAsync(December, rent: 15500);
        await _rent.ChangeAsync(lease, January.AddDays(15), ("BASE_RENT", 31000, 1));

        var invoice = (await _rent.InvoiceAsync(lease, January)).Value;

        Assert.Equal([(January, 7500m), (January.AddDays(15), 16000m)], invoice.Lines.Select(line => (line.FirstDay, line.Amount)));
    }

    [Fact]
    public async Task Switching_from_three_months_to_monthly_ends_the_old_period_early()
    {
        var lease = await _rent.LetAsync(December, charges: [("BASE_RENT", 9000, 3)]);
        await _rent.ChangeAsync(lease, January, ("BASE_RENT", 3500, 1));

        Assert.Equal(3000, (await _rent.InvoiceAsync(lease, December)).Value.Total);
        Assert.Equal(3500, (await _rent.InvoiceAsync(lease, January)).Value.Total);
        Assert.Equal(3500, (await _rent.InvoiceAsync(lease, February)).Value.Total);
    }

    [Fact]
    public async Task A_charge_paid_once_is_not_charged_again_by_new_terms()
    {
        var lease = await _rent.LetAsync(December, charges: [("OTHER", 2000, null)]);
        await _rent.ChangeAsync(lease, January, ("BASE_RENT", 16000, 1), ("OTHER", 2000, null));

        Assert.Equal(17000, (await _rent.InvoiceAsync(lease, December)).Value.Total);
        Assert.Equal(16000, (await _rent.InvoiceAsync(lease, January)).Value.Total);
    }

    [Fact]
    public async Task A_run_invoices_every_lease_once_however_often_it_is_repeated()
    {
        var first = await _rent.LetAsync(December, charges: [("WATER", 100, null)]);
        await _rent.LetAsync(December, charges: [("BASE_RENT", 9000, 3)]);
        var left = await _rent.LetAsync(November, charges: [("WATER", 100, null)]);
        await _rent.EndAsync(left, new DateOnly(2026, 12, 20));
        await _rent.BillAsync(left, "WATER", December, reading: 7, previous: 0);
        await _rent.LetAsync(February);
        var wrong = await _rent.LetAsync(December);
        await _rent.World.Leases.VoidAsync(wrong.Id, "Mistake", Cancellation);

        var run = await RunAsync(January);
        Assert.Equal([("LSE-00001", 15000m), ("LSE-00003", 700m)], run.Made.Select(invoice => (invoice.LeaseNumber, invoice.Total)));
        Assert.Equal((January, 0, 1), (run.Month, run.AlreadyMade, run.NothingToCharge));

        var again = await RunAsync(January);
        Assert.Equal((0, 2), (again.Made.Count, again.AlreadyMade));
        Assert.Equal(["INV-00003"], (await RunAsync(February, first.PropertyId)).Made.Select(invoice => invoice.Number));
        Expect.Invalid(await _rent.World.Invoices.RunAsync(new InvoiceRunRequest(null), Cancellation), "Month");
        Expect.Fails(await _rent.World.Invoices.RunAsync(new InvoiceRunRequest(January, Guid.NewGuid()), Cancellation), "property.not_found");
    }

    [Fact]
    public async Task Two_runs_at_the_same_moment_make_one_invoice()
    {
        var lease = await _rent.LetAsync(December);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => RunAsync(January), Cancellation)));

        Assert.Single(await SearchAsync(new InvoiceSearch(LeaseId: lease.Id, IncludeVoided: true)));
    }

    [Fact]
    public async Task A_wrong_invoice_is_voided_counts_as_zero_and_is_made_again_with_the_same_water()
    {
        var lease = await _rent.LetAsync(December, charges: [("WATER", 100, null)]);
        var bill = (await _rent.BillAsync(lease, "WATER", December, reading: 7, previous: 0)).Value;
        var wrong = (await _rent.InvoiceAsync(lease, January)).Value;

        Expect.Fails(await _rent.InvoiceAsync(lease, January), "invoice.already_made");
        Expect.Fails(await _rent.World.UtilityBills.VoidAsync(bill.Id, "Mistake", Cancellation), "utility_bill.on_invoice");
        Expect.Invalid(await _rent.VoidAsync(wrong, " "), "Reason");
        var voided = (await _rent.VoidAsync(wrong, "Wrong reading")).Value;
        Assert.Equal((InvoiceStatus.Void, 15700m, 0m, "Wrong reading"), (voided.Status, voided.Total, voided.Left, voided.Voided?.Reason));
        Expect.Fails(await _rent.VoidAsync(wrong), "invoice.already_voided");

        Assert.True((await _rent.World.UtilityBills.VoidAsync(bill.Id, "Mistake", Cancellation)).IsSuccess);
        await _rent.BillAsync(lease, "WATER", December, reading: 5, previous: 0);
        Assert.Equal(("INV-00002", 15500m), (await _rent.InvoiceAsync(lease, January)).Value is { } right ? (right.Number, right.Total) : default);
        Assert.Single(await SearchAsync(new InvoiceSearch()));
        Assert.Equal(2, (await SearchAsync(new InvoiceSearch(IncludeVoided: true))).Count);
    }

    [Fact]
    public async Task A_set_amount_billed_by_hand_is_not_charged_twice()
    {
        var lease = await _rent.LetAsync(December, charges: [("GARBAGE", 300, 1)]);
        await _rent.BillAsync(lease, "GARBAGE", January);

        Assert.Equal(15300, (await _rent.InvoiceAsync(lease, December)).Value.Total);
        Assert.Equal(15300, (await _rent.InvoiceAsync(lease, January)).Value.Total);
        Expect.Fails(await _rent.BillAsync(lease, "GARBAGE", December), "utility_bill.already_billed");
        Assert.True((await _rent.BillAsync(lease, "GARBAGE", February)).IsSuccess);
        Assert.Equal(15300, (await _rent.InvoiceAsync(lease, February)).Value.Total);
    }

    [Fact]
    public async Task A_lease_change_that_would_make_an_invoice_wrong_waits_until_it_is_voided()
    {
        var lease = await _rent.LetAsync(December);
        await _rent.InvoiceAsync(lease, December);
        var january = (await _rent.InvoiceAsync(lease, January)).Value;
        var movedOut = new DateOnly(2027, 1, 20);

        Expect.Fails(await _rent.EndAsync(lease, movedOut), "lease.already_invoiced");
        Expect.Fails(await _rent.ChangeAsync(lease, January, ("BASE_RENT", 16000, 1)), "lease.already_invoiced");
        Assert.Null((await _rent.World.Leases.GetAsync(lease.Id, Cancellation)).Value.LastDay);
        Assert.True((await _rent.EndAsync(lease, new DateOnly(2027, 1, 31))).IsSuccess);
        Assert.True((await _rent.World.Leases.ContinueAsync(lease.Id, Cancellation)).IsSuccess);
        Assert.True((await _rent.ChangeAsync(lease, February, ("BASE_RENT", 16000, 1))).IsSuccess);

        await _rent.VoidAsync(january);
        Assert.True((await _rent.EndAsync(lease, movedOut)).IsSuccess);
        Assert.Equal(9677.42m, (await _rent.InvoiceAsync(lease, January)).Value.Total);
        Expect.Fails(await _rent.World.Leases.ContinueAsync(lease.Id, Cancellation), "lease.already_invoiced");
        Expect.Fails(await _rent.World.Leases.VoidAsync(lease.Id, "Mistake", Cancellation), "lease.has_invoices");
    }

    [Fact]
    public async Task A_lease_that_charges_whole_months_changes_only_on_the_first_and_can_end_on_any_day()
    {
        var lease = await _rent.LetAsync(December, inFull: true);
        await _rent.InvoiceAsync(lease, January);

        Expect.Invalid(await _rent.ChangeAsync(lease, February.AddDays(9), ("BASE_RENT", 16000, 1)), "EffectiveFrom");
        Assert.True((await _rent.EndAsync(lease, new DateOnly(2027, 1, 20))).IsSuccess);
    }

    [Fact]
    public async Task Only_a_signed_lease_can_be_invoiced_from_its_first_month_to_the_next()
    {
        var lease = await _rent.LetAsync(December);
        var draft = await _rent.World.Leases.CreateAsync(
            new LeaseRequest { Units = [new(lease.Units[0].UnitId)], TenantIds = [lease.Terms.Tenants[0].PartyId], StartsOn = February, DueDay = 5, Charges = await _rent.ChargesAsync(("BASE_RENT", 1, 1)) },
            Cancellation);

        Expect.Invalid(await _rent.InvoiceAsync(lease, null), "Month");
        Expect.Invalid(await _rent.InvoiceAsync(lease, November), "Month");
        Expect.Invalid(await _rent.InvoiceAsync(lease, new DateOnly(2027, 3, 1)), "Month");
        Expect.Fails(await _rent.InvoiceAsync(draft.Value, February), "lease.not_signed");
        Assert.Equal(InvoiceStatus.Unpaid, (await _rent.InvoiceAsync(lease, February)).Value.Status);

        _rent.World.Organization.Id = 2;
        Expect.Fails(await _rent.InvoiceAsync(lease, January), "lease.not_found");
        Assert.Empty(await SearchAsync(new InvoiceSearch(IncludeVoided: true)));
    }

    [Fact]
    public async Task An_invoice_keeps_the_names_and_prices_it_was_made_with()
    {
        var lease = await _rent.LetAsync(December);
        var before = (await _rent.InvoiceAsync(lease, January)).Value;
        var unit = (await _rent.World.Units.GetAsync(lease.Units[0].UnitId, Cancellation)).Value;
        await _rent.World.Units.UpdateAsync(unit.Id, new UnitRequest { UnitCategoryId = unit.UnitCategoryId, UnitNumber = "Mango House" }, Cancellation);
        await _rent.ChangeAsync(lease, February, ("BASE_RENT", 99000, 1));

        var after = await _rent.ShowAsync(before);

        Assert.Equal((15000m, "A1"), (after.Total, after.Rooms.Single()));
        Assert.Equal([before.Id], (await SearchAsync(new InvoiceSearch(lease.PropertyId, lease.Id, lease.Terms.Tenants[0].PartyId, new DateOnly(2027, 1, 31)))).Select(found => found.Id));
        Assert.Empty(await SearchAsync(new InvoiceSearch(Month: December)));
    }

    private async Task<InvoiceRunResponse> RunAsync(DateOnly month, Guid? propertyId = null) =>
        (await _rent.World.Invoices.RunAsync(new InvoiceRunRequest(month, propertyId), Cancellation)).Value;

    private async Task<IReadOnlyList<InvoiceSummary>> SearchAsync(InvoiceSearch search) =>
        (await _rent.World.Invoices.SearchAsync(search, new PageRequest(1, 50), Cancellation)).Items;
}
