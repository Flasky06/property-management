using PropertyManagement.Entities;
using PropertyManagement.Models;
using static PropertyManagement.Tests.RentWorld;

namespace PropertyManagement.Tests;

/// <summary>Today is 15 January 2027.</summary>
public sealed class PaymentServiceTests
{
    private readonly RentWorld _rent = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_payment_settles_the_oldest_invoice_first_and_the_rest_waits_for_the_next_one()
    {
        var lease = await _rent.LetAsync(December);
        var (december, january) = ((await _rent.InvoiceAsync(lease, December)).Value, (await _rent.InvoiceAsync(lease, January)).Value);

        var first = (await _rent.PayAsync(lease, 20000, December.AddDays(3), "QAB1")).Value;

        Assert.Equal([("INV-00001", 15000m), ("INV-00002", 5000m)], first.UsedFor.Select(used => (used.Number, used.Amount)));
        Assert.Equal((InvoiceStatus.Paid, 0m), (await _rent.ShowAsync(december)) is var paid ? (paid.Status, paid.Left) : default);
        Assert.Equal((InvoiceStatus.Overdue, 5000m, 10000m), (await _rent.ShowAsync(january)) is var part ? (part.Status, part.Paid, part.Left) : default);

        var second = (await _rent.PayAsync(lease, 12500, January.AddDays(9), "QAB2")).Value;
        Assert.Equal(("PAY-00002", 2500m), (second.Number, second.Unused));

        var february = (await _rent.InvoiceAsync(lease, February)).Value;
        Assert.Equal((InvoiceStatus.PartlyPaid, 2500m, 12500m), (february.Status, february.Paid, february.Left));
        Assert.Equal([("PAY-00002", "M-Pesa", "QAB2", 2500m)], february.Payments.Select(used => (used.Number, used.Method, used.TransactionCode, used.Amount)));
        Assert.Equal(0, (await _rent.World.Payments.GetAsync(second.Id, Cancellation)).Value.Unused);
    }

    [Fact]
    public async Task A_transaction_code_can_be_used_once_for_each_method_until_it_is_voided()
    {
        var (jane, other) = (await _rent.LetAsync(December), await _rent.LetAsync(December, tenant: "Other"));
        var payment = (await _rent.PayAsync(jane, 15000, January, " QAB1CD ")).Value;

        var repeated = await _rent.PayAsync(other, 9000, January.AddDays(1), "qab1cd");

        Expect.Fails(repeated, "payment.code_already_used");
        Assert.Equal("M-Pesa code QAB1CD was already recorded as PAY-00001: 15,000 KES for LSE-00001, paid on 1 January 2027.", repeated.Error!.Message);
        Assert.True((await _rent.PayAsync(other, 9000, January, "QAB1CD", "BANK_TRANSFER")).IsSuccess);
        await _rent.World.Payments.VoidAsync(payment.Id, "Wrong tenant", Cancellation);
        Assert.True((await _rent.PayAsync(other, 15000, January, "QAB1CD")).IsSuccess);
    }

    [Fact]
    public async Task The_same_cash_payment_twice_has_to_be_confirmed()
    {
        var lease = await _rent.LetAsync(December);
        await _rent.PayAsync(lease, 5000, January, null, "CASH");

        Expect.Fails(await _rent.PayAsync(lease, 5000, January, null, "CASH"), "payment.similar_exists");
        Assert.True((await _rent.PayAsync(lease, 5000, January.AddDays(1), null, "CASH")).IsSuccess);
        Assert.True((await _rent.PayAsync(lease, 5001, January, null, "CASH")).IsSuccess);
        var confirmed = await _rent.PaymentAsync(5000, January, null, "CASH") with { AllowSimilar = true };
        Assert.True((await _rent.World.Payments.CreateAsync(lease.Id, confirmed, Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task What_a_voided_payment_had_settled_is_owed_again()
    {
        var lease = await _rent.LetAsync(December);
        var invoice = (await _rent.InvoiceAsync(lease, January)).Value;
        var bounced = (await _rent.PayAsync(lease, 15000, January, "CHQ-1", "CHEQUE")).Value;

        Expect.Invalid(await _rent.World.Payments.VoidAsync(bounced.Id, null, Cancellation), "Reason");
        var voided = (await _rent.World.Payments.VoidAsync(bounced.Id, "Cheque bounced", Cancellation)).Value;

        Assert.Equal((15000m, 0m, "Cheque bounced"), (voided.Amount, voided.Unused, voided.Voided?.Reason));
        Assert.Empty(voided.UsedFor);
        Assert.Equal(15000, (await _rent.ShowAsync(invoice)).Left);
        Expect.Fails(await _rent.World.Payments.VoidAsync(bounced.Id, "Again", Cancellation), "payment.already_voided");
        Expect.Fails(await _rent.World.Payments.VoidAsync(Guid.NewGuid(), "Again", Cancellation), "payment.not_found");
    }

    [Fact]
    public async Task Money_stays_on_the_lease_when_its_invoice_is_voided()
    {
        var lease = await _rent.LetAsync(December);
        var wrong = (await _rent.InvoiceAsync(lease, January)).Value;
        var payment = (await _rent.PayAsync(lease, 15000, January, "QAB1")).Value;

        await _rent.VoidAsync(wrong);
        Assert.Equal(15000, (await _rent.World.Payments.GetAsync(payment.Id, Cancellation)).Value.Unused);

        Assert.Equal(InvoiceStatus.Paid, (await _rent.InvoiceAsync(lease, January)).Value.Status);
        Expect.Fails(await _rent.World.Leases.VoidAsync(lease.Id, "Mistake", Cancellation), "lease.has_invoices");
    }

    [Fact]
    public async Task Everything_missing_or_wrong_is_named()
    {
        var lease = await _rent.LetAsync(December);
        var good = await _rent.PaymentAsync(100, January, "QAB1");

        Expect.Invalid(await _rent.World.Payments.CreateAsync(lease.Id, new PaymentRequest(), Cancellation), "Amount", "PaidOn", "PaymentMethodId");
        await Refused(good with { Amount = 0 }, "Amount");
        await Refused(good with { Amount = -5 }, "Amount");
        await Refused(good with { Amount = 10.005m }, "Amount");
        await Refused(good with { PaidOn = TestWorld.Today.AddDays(1) }, "PaidOn");
        await Refused(good with { PaidOn = new DateOnly(2017, 1, 1) }, "PaidOn");
        await Refused(good with { TransactionCode = "  " }, "TransactionCode");
        Expect.Fails(await _rent.World.Payments.CreateAsync(Guid.NewGuid(), good, Cancellation), "lease.not_found");

        var method = (await _rent.World.PaymentMethods.ListAsync(Cancellation)).Single(existing => existing.Code == "MPESA");
        await _rent.World.PaymentMethods.UpdateAsync(method.Id, new PaymentMethodRequest { Name = "M-Pesa till", IsActive = false }, Cancellation);
        await Refused(good, "PaymentMethodId");

        async Task Refused(PaymentRequest request, string field) => Expect.Invalid(await _rent.World.Payments.CreateAsync(lease.Id, request, Cancellation), field);
    }

    [Fact]
    public async Task Payments_are_found_by_method_code_day_and_tenant_and_never_by_another_organization()
    {
        var (jane, other) = (await _rent.LetAsync(December), await _rent.LetAsync(December, tenant: "Other"));
        await _rent.PayAsync(jane, 100, December, "QAB1");
        await _rent.PayAsync(jane, 200, January, null, "CASH");
        var last = (await _rent.PayAsync(other, 300, January.AddDays(1), "QAB3")).Value;

        Assert.Equal([300m, 200m, 100m], await SearchAsync(new PaymentSearch()));
        Assert.Equal([200m, 100m], await SearchAsync(new PaymentSearch(TenantId: jane.Terms.Tenants[0].PartyId)));
        Assert.Equal([200m, 100m], await SearchAsync(new PaymentSearch(LeaseId: jane.Id)));
        Assert.Equal([300m], await SearchAsync(new PaymentSearch(other.PropertyId, PaymentMethodId: last.PaymentMethodId)));
        Assert.Equal([100m], await SearchAsync(new PaymentSearch(TransactionCode: "qab1 ")));
        Assert.Equal([200m], await SearchAsync(new PaymentSearch(From: January, To: January)));

        _rent.World.Organization.Id = 2;
        Assert.Empty(await SearchAsync(new PaymentSearch(IncludeVoided: true)));
        Expect.Fails(await _rent.World.Payments.GetAsync(last.Id, Cancellation), "payment.not_found");
    }

    private async Task<IEnumerable<decimal>> SearchAsync(PaymentSearch search) =>
        (await _rent.World.Payments.SearchAsync(search, new PageRequest(1, 50), Cancellation)).Items.Select(payment => payment.Amount);
}
