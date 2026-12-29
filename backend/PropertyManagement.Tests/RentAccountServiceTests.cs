using PropertyManagement.Entities;
using PropertyManagement.Models;
using static PropertyManagement.Tests.RentWorld;

namespace PropertyManagement.Tests;

/// <summary>Today is 15 January 2027.</summary>
public sealed class RentAccountServiceTests
{
    private readonly RentWorld _rent = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_account_shows_each_month_with_its_water_payments_arrears_and_money_ahead()
    {
        var lease = await _rent.LetAsync(November, charges: [("WATER", 100, null)]);
        await _rent.BillAsync(lease, "WATER", December, reading: 8, previous: 0);
        foreach (var month in new[] { November, December, January })
        {
            await _rent.InvoiceAsync(lease, month);
        }

        await _rent.PayAsync(lease, 20000, November.AddDays(4), "QAB1");
        await _rent.PayAsync(lease, 5000, December.AddDays(4), "QAB2");

        var account = (await _rent.World.Accounts.GetForLeaseAsync(lease.Id, Cancellation)).Value;

        Assert.Equal((45800m, 25000m, 20800m, 20800m, 0m), (account.Charged, account.Paid, account.Owed, account.Arrears, account.Overpaid));
        Assert.Equal(
            [
                (January, 15000m, 0m, 15000m, 0m, 20800m),
                (December, 15800m, 10000m, 5800m, 0m, 5800m),
                (November, 15000m, 15000m, 0m, 5000m, -5000m),
            ],
            account.Months.Select(month => (month.Month, month.Charged, month.Paid, month.Arrears, month.Overpaid, month.Balance)));
        Assert.Equal([("Rent", 15000m, 5000m), ("Water", 800m, 800m)], account.Months[1].Charges.Select(charge => (charge.Charge, charge.Amount, charge.Left)));
        Assert.Equal([("QAB1", 5000m), ("QAB2", 5000m)], account.Months[1].Payments.Select(used => (used.TransactionCode, used.Amount)));
    }

    [Fact]
    public async Task Money_paid_ahead_shows_as_overpaid_and_rent_that_is_not_due_is_not_in_arrears()
    {
        var lease = await _rent.LetAsync(January);
        await _rent.PayAsync(lease, 40000, January, "QAB1");
        await _rent.InvoiceAsync(lease, January);
        Assert.Equal((0m, 25000m), (await AccountAsync(lease)) is var ahead ? (ahead.Owed, ahead.Overpaid) : default);

        var other = await _rent.LetAsync(January);
        await _rent.InvoiceAsync(other, February);

        Assert.Equal((15000m, 0m), (await AccountAsync(other)) is var notDue ? (notDue.Owed, notDue.Arrears) : default);
        Assert.Empty((await ArrearsAsync()).Leases.Items);
    }

    [Fact]
    public async Task Arrears_list_who_owes_longest_first_with_a_total_for_each_currency()
    {
        var january = await _rent.LetAsync(January, rent: 9000, tenant: "January");
        var december = await _rent.LetAsync(December, tenant: "December");
        var paid = await _rent.LetAsync(December, tenant: "Paid");
        var left = await _rent.LetAsync(November, rent: 4000, tenant: "Left");
        await _rent.EndAsync(left, new DateOnly(2026, 11, 30));
        foreach (var month in new[] { November, December, January })
        {
            await _rent.World.Invoices.RunAsync(new InvoiceRunRequest(month), Cancellation);
        }

        await _rent.PayAsync(paid, 30000, January, "QAB1");
        await _rent.PayAsync(december, 5000, January, "QAB2");

        var arrears = await ArrearsAsync();

        Assert.Equal(
            [("Test Left", 4000m, 71), ("Test December", 25000m, 41), ("Test January", 9000m, 10)],
            arrears.Leases.Items.Select(lease => (lease.Tenants.Single(), lease.Arrears, lease.DaysOverdue)));
        Assert.Equal(2, arrears.Leases.Items[1].Invoices.Count);
        Assert.Equal(("KES", 38000m, 3), Assert.Single(arrears.Totals) is var total ? (total.CurrencyCode, total.Arrears, total.Leases) : default);
        Assert.Equal(["Test January"], (await ArrearsAsync(january.PropertyId)).Leases.Items.Single().Tenants);
        var second = (await _rent.World.Accounts.FindArrearsAsync(null, new PageRequest(2, 2), Cancellation)).Value;
        Assert.Equal((1, 3, 38000m), (second.Leases.Items.Count, second.Leases.TotalCount, second.Totals[0].Arrears));
        Expect.Fails(await _rent.World.Accounts.FindArrearsAsync(Guid.NewGuid(), new PageRequest(1, 1), Cancellation), "property.not_found");

        _rent.World.Organization.Id = 2;
        Assert.Empty((await ArrearsAsync()).Totals);
    }

    [Fact]
    public async Task A_rooms_history_shows_every_tenant_and_the_empty_months()
    {
        var room = await _rent.AddRoomAsync("Mango House");
        var first = await _rent.LetAsync(new DateOnly(2026, 9, 1), tenant: "First", room: room);
        await _rent.EndAsync(first, new DateOnly(2026, 10, 10));
        var second = await _rent.LetAsync(new DateOnly(2026, 10, 20), tenant: "Second", room: room);
        await _rent.EndAsync(second, new DateOnly(2026, 11, 30));
        var third = await _rent.LetAsync(January, tenant: "Third", room: room);
        await _rent.InvoiceAsync(third, January);
        await _rent.PayAsync(third, 15000, January.AddDays(3), "QAB1");

        var history = (await _rent.World.Accounts.GetForUnitAsync(room, Cancellation)).Value;

        Assert.Equal(
            [(1, "Test Third"), (12, "vacant"), (11, "Test Second"), (10, "Test Second"), (10, "Test First"), (9, "Test First")],
            history.Select(month => (month.Month.Month, month.IsVacant ? "vacant" : month.Tenants.Single())));
        Assert.Equal((new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 10)), (history[4].FirstDay, history[4].LastDay));
        Assert.Equal((15000m, 15000m, "M-Pesa", "QAB1"), (history[0].Charged, history[0].Paid, history[0].Payments[0].Method, history[0].Payments[0].TransactionCode));
        Expect.Fails(await _rent.World.Accounts.GetForUnitAsync(Guid.NewGuid(), Cancellation), "unit.not_found");
        Assert.True(Assert.Single((await _rent.World.Accounts.GetForUnitAsync(await _rent.AddRoomAsync(), Cancellation)).Value).IsVacant);
    }

    [Fact]
    public async Task A_tenants_history_follows_them_from_room_to_room()
    {
        var first = await _rent.LetAsync(November);
        var tenant = first.Terms.Tenants[0].PartyId;
        await _rent.EndAsync(first, new DateOnly(2026, 12, 31));
        await _rent.LetAsync(January, room: await _rent.AddRoomAsync("B2"), tenantId: tenant);

        var history = (await _rent.World.Accounts.GetForTenantAsync(tenant, Cancellation)).Value;

        Assert.Equal([(January, "B2"), (December, "A1"), (November, "A1")], history.Select(month => (month.Month, month.Rooms.Single())));
        Expect.Fails(await _rent.World.Accounts.GetForTenantAsync(Guid.NewGuid(), Cancellation), "party.not_found");
    }

    [Fact]
    public async Task Voided_records_count_as_zero_everywhere()
    {
        var lease = await _rent.LetAsync(January);
        await _rent.VoidAsync((await _rent.InvoiceAsync(lease, January)).Value);
        await _rent.World.Payments.VoidAsync((await _rent.PayAsync(lease, 100, January, "QAB1")).Value.Id, "Mistake", Cancellation);

        var account = await AccountAsync(lease);

        Assert.Equal((0m, 0m, 0m, 0m), (account.Charged, account.Paid, account.Owed, account.Overpaid));
        Assert.Equal((0m, 0m), (account.Months.Single().Charged, account.Months.Single().Balance));
        Assert.Empty((await ArrearsAsync()).Leases.Items);
    }

    private async Task<RentAccountResponse> AccountAsync(LeaseResponse lease) =>
        (await _rent.World.Accounts.GetForLeaseAsync(lease.Id, Cancellation)).Value;

    private async Task<ArrearsResponse> ArrearsAsync(Guid? propertyId = null) =>
        (await _rent.World.Accounts.FindArrearsAsync(propertyId, new PageRequest(1, 50), Cancellation)).Value;
}
