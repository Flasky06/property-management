using PropertyManagement.Entities;
using PropertyManagement.Models;
using static PropertyManagement.Tests.RentWorld;

namespace PropertyManagement.Tests;

/// <summary>Where lease changes, bills and invoices meet. Today is 15 January 2027.</summary>
public sealed class LeaseBillingTests
{
    private readonly RentWorld _rent = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_change_cannot_be_voided_once_a_bill_uses_its_price()
    {
        var lease = await _rent.LetAsync(December, charges: [("GARBAGE", 300, 1)]);
        await _rent.ChangeAsync(lease, February, ("BASE_RENT", 15000, 1), ("GARBAGE", 500, 1));
        var bill = (await _rent.BillAsync(lease, "GARBAGE", February)).Value;
        Assert.Equal(500, bill.Total);

        Expect.Fails(await _rent.World.Leases.VoidChangeAsync(lease.Id, "Mistake", Cancellation), "lease.already_billed");

        await _rent.World.UtilityBills.VoidAsync(bill.Id, "Mistake", Cancellation);
        Assert.True((await _rent.World.Leases.VoidChangeAsync(lease.Id, "Mistake", Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task A_change_that_would_have_started_after_the_tenant_left_is_never_shown_as_their_terms()
    {
        var lease = await _rent.LetAsync(November);
        await _rent.ChangeAsync(lease, February, ("BASE_RENT", 99000, 1));
        await _rent.EndAsync(lease, new DateOnly(2027, 1, 31));

        _rent.World.Organization.Today = new DateOnly(2027, 3, 1);

        var shown = (await _rent.World.Leases.GetAsync(lease.Id, Cancellation)).Value;
        Assert.Equal((LeaseStatus.Ended, 1, 15000m), (shown.Status, shown.Terms.Version, shown.Terms.Charges.Single().Amount));
    }

    [Fact]
    public async Task A_price_per_unit_is_never_charged_as_a_set_amount()
    {
        var lease = await _rent.LetAsync(December, charges: [("WATER", 150, null)]);
        var water = (await _rent.World.ChargeTypes.ListAsync(Cancellation)).Single(charge => charge.Code == "WATER");
        var changed = await _rent.World.ChargeTypes.UpdateAsync(
            water.Id, new ChargeTypeRequest { Name = "Water", BillingTiming = BillingTiming.Advance, Calculation = ChargeCalculation.Fixed, IsActive = true }, Cancellation);
        Assert.True(changed.IsSuccess);
        await _rent.ChangeAsync(lease, January, ("BASE_RENT", 15000, 1), ("WATER", 500, null));

        Assert.Equal(15000, (await _rent.InvoiceAsync(lease, December)).Value.Total);
        Assert.Equal(15500, (await _rent.InvoiceAsync(lease, January)).Value.Total);
    }
}
