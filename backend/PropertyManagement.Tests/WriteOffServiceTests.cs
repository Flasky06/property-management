using PropertyManagement.Entities;
using PropertyManagement.Models;
using static PropertyManagement.Tests.RentWorld;

namespace PropertyManagement.Tests;

/// <summary>Today is 15 January 2027.</summary>
public sealed class WriteOffServiceTests
{
    private readonly RentWorld _rent = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_tenant_who_left_owing_stays_in_arrears_until_the_landlord_writes_it_off()
    {
        var lease = await LetAndInvoiceAsync(November, December);
        await _rent.EndAsync(lease, new DateOnly(2026, 12, 31));
        await _rent.PayAsync(lease, 10000, November, "QAB1");

        var owing = (await ArrearsAsync()).Leases.Items.Single();
        Assert.Equal((LeaseStatus.Ended, 20000m), (owing.LeaseStatus, owing.Arrears));

        var some = (await _rent.WriteOffAsync(lease, 8000)).Value;
        Assert.Equal(("WOF-00001", 8000m, TestWorld.Today, "Agreed when they left"), (some.Number, some.Amount, some.WrittenOffOn, some.Reason));
        Assert.Equal([("INV-00001", 5000m), ("INV-00002", 3000m)], some.Invoices.Select(part => (part.Number, part.Amount)));
        Assert.Equal(12000, (await ArrearsAsync()).Leases.Items.Single().Arrears);

        await _rent.WriteOffAsync(lease, 12000);
        Assert.Empty((await ArrearsAsync()).Leases.Items);
        var account = await _rent.AccountAsync(lease);
        Assert.Equal((30000m, 10000m, 20000m, 0m, 0m), (account.Charged, account.Paid, account.WrittenOff, account.Owed, account.Overpaid));
    }

    [Fact]
    public async Task Some_or_all_of_one_bill_can_be_written_off()
    {
        var lease = await LetAndInvoiceAsync(November, December, January);
        var december = await FindInvoiceAsync(lease, December);

        await _rent.WriteOffAsync(lease, 6000, december);
        var part = await _rent.ShowAsync(december);
        Assert.Equal((InvoiceStatus.Overdue, 0m, 6000m, 9000m), (part.Status, part.Paid, part.WrittenOff, part.Left));

        await _rent.WriteOffAsync(lease, 9000, december);
        var all = await _rent.ShowAsync(december);
        Assert.Equal((InvoiceStatus.WrittenOff, 15000m, 0m), (all.Status, all.WrittenOff, all.Left));
        Assert.Equal([("WOF-00001", 6000m), ("WOF-00002", 9000m)], all.WriteOffs.Select(use => (use.Number, use.Amount)));

        // The oldest bill that is still owed comes first, so December is skipped.
        await _rent.PayAsync(lease, 20000, January, "QAB1");
        Assert.Equal((15000m, 0m, 5000m), (await PaidAsync(lease, November), await PaidAsync(lease, December), await PaidAsync(lease, January)));
    }

    [Fact]
    public async Task A_payment_stays_on_the_charge_it_was_made_for()
    {
        var lease = await _rent.LetAsync(January, charges: [("GARBAGE", 300, 1)]);
        await _rent.InvoiceAsync(lease, January);
        await _rent.PayAsync(lease, 15000, January, "QAB1");
        await _rent.WriteOffAsync(lease, 300);

        var month = (await _rent.AccountAsync(lease)).Months.Single();

        Assert.Equal((15300m, 15000m, 300m, 0m), (month.Charged, month.Paid, month.WrittenOff, month.Balance));
        Assert.All(month.Charges, charge => Assert.Equal(0, charge.Left));
        await _rent.World.Payments.VoidAsync((await PaymentAsync(lease)).Id, "Bounced", Cancellation);
        Assert.Equal([("Rent", 15000m), ("Garbage collection", 0m)], (await _rent.AccountAsync(lease)).Months.Single().Charges.Select(charge => (charge.Charge, charge.Left)));
    }

    [Fact]
    public async Task Writing_off_a_bill_that_is_not_due_yet_does_not_make_the_tenant_ahead_this_month()
    {
        var lease = await LetAndInvoiceAsync(January, February);
        await _rent.WriteOffAsync(lease, 15000, await FindInvoiceAsync(lease, February));

        var months = (await _rent.AccountAsync(lease)).Months;

        Assert.Equal([(February, 15000m), (January, 15000m)], months.Select(month => (month.Month, month.Balance)));
    }

    [Fact]
    public async Task When_the_tenant_pays_after_all_the_write_off_is_voided_and_the_bill_is_owed_again()
    {
        var lease = await LetAndInvoiceAsync(January);
        var invoice = await FindInvoiceAsync(lease, January);
        var writeOff = (await _rent.WriteOffAsync(lease, 15000)).Value;

        Expect.Fails(await _rent.VoidAsync(invoice), "invoice.has_write_off");
        Expect.Invalid(await _rent.World.WriteOffs.VoidAsync(writeOff.Id, " ", Cancellation), "Reason");
        Assert.Equal("They paid", (await _rent.World.WriteOffs.VoidAsync(writeOff.Id, "They paid", Cancellation)).Value.Voided?.Reason);

        Assert.Equal((InvoiceStatus.Overdue, 15000m), (await _rent.ShowAsync(invoice)) is var owed ? (owed.Status, owed.Left) : default);
        Expect.Fails(await _rent.World.WriteOffs.VoidAsync(writeOff.Id, "Again", Cancellation), "write_off.already_voided");
        Assert.True((await _rent.VoidAsync(invoice)).IsSuccess);
    }

    [Fact]
    public async Task Never_more_than_what_is_owed_and_always_with_a_reason()
    {
        var lease = await LetAndInvoiceAsync(December, January);
        var other = await LetAndInvoiceAsync(January);
        var january = await FindInvoiceAsync(lease, January);

        Expect.Invalid(await _rent.WriteOffAsync(lease, null, reason: null), "Amount", "Reason");
        Expect.Invalid(await _rent.WriteOffAsync(lease, 0), "Amount");
        Expect.Invalid(await _rent.WriteOffAsync(lease, 10.005m), "Amount");
        Expect.Invalid(await _rent.WriteOffAsync(lease, 30001), "Amount");
        Expect.Invalid(await _rent.WriteOffAsync(lease, 15001, january), "Amount");
        Expect.Invalid(await _rent.WriteOffAsync(lease, 100, await FindInvoiceAsync(other, January)), "InvoiceId");

        await _rent.WriteOffAsync(lease, 5000);
        Expect.Fails(await _rent.WriteOffAsync(lease, 5000), "write_off.similar_exists");
        Assert.True((await _rent.WriteOffAsync(lease, 5000, allowSimilar: true)).IsSuccess);
        await _rent.WriteOffAsync(lease, 20000);
        Expect.Fails(await _rent.WriteOffAsync(lease, 1), "write_off.nothing_owed");
    }

    [Fact]
    public async Task Write_offs_are_listed_and_never_shown_to_another_organization()
    {
        var (lease, other) = (await LetAndInvoiceAsync(January), await LetAndInvoiceAsync(January));
        var writeOff = (await _rent.WriteOffAsync(lease, 100)).Value;
        await _rent.WriteOffAsync(other, 200);

        Assert.Equal([200m, 100m], await SearchAsync(new WriteOffSearch()));
        Assert.Equal([100m], await SearchAsync(new WriteOffSearch(lease.PropertyId, lease.Id, lease.Terms.Tenants[0].PartyId, TestWorld.Today, TestWorld.Today)));
        Assert.Empty(await SearchAsync(new WriteOffSearch(From: TestWorld.Today.AddDays(1))));

        _rent.World.Organization.Id = 2;
        Assert.Empty(await SearchAsync(new WriteOffSearch(IncludeVoided: true)));
        Expect.Fails(await _rent.World.WriteOffs.GetAsync(writeOff.Id, Cancellation), "write_off.not_found");
        Expect.Fails(await _rent.WriteOffAsync(lease, 100), "lease.not_found");
    }

    private async Task<LeaseResponse> LetAndInvoiceAsync(params DateOnly[] months)
    {
        var lease = await _rent.LetAsync(months[0]);
        foreach (var month in months)
        {
            await _rent.InvoiceAsync(lease, month);
        }

        return lease;
    }

    private async Task<InvoiceSummary> FindInvoiceAsync(LeaseResponse lease, DateOnly month) =>
        (await _rent.World.Invoices.SearchAsync(new InvoiceSearch(LeaseId: lease.Id, Month: month), new PageRequest(1, 1), Cancellation)).Items[0];

    private async Task<decimal> PaidAsync(LeaseResponse lease, DateOnly month) => (await FindInvoiceAsync(lease, month)).Paid;

    private async Task<PaymentResponse> PaymentAsync(LeaseResponse lease) =>
        (await _rent.World.Payments.SearchAsync(new PaymentSearch(LeaseId: lease.Id), new PageRequest(1, 1), Cancellation)).Items[0];

    private async Task<ArrearsResponse> ArrearsAsync() => (await _rent.World.Accounts.FindArrearsAsync(null, new PageRequest(1, 50), Cancellation)).Value;

    private async Task<IEnumerable<decimal>> SearchAsync(WriteOffSearch search) =>
        (await _rent.World.WriteOffs.SearchAsync(search, new PageRequest(1, 50), Cancellation)).Items.Select(writeOff => writeOff.Amount);
}
