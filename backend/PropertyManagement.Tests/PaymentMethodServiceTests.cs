using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Tests;

public sealed class PaymentMethodServiceTests
{
    private static readonly NewPaymentMethodRequest Paybill = new()
    {
        Code = "paybill", Name = "Paybill", Kind = PaymentMethodKind.MobileMoney, Instructions = "Paybill 000000, account: your room number", RequiresReference = true,
    };

    private readonly TestWorld _world = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_organization_starts_with_the_common_methods_and_adding_them_again_changes_nothing()
    {
        await _world.PaymentMethods.AddMissingDefaultsAsync(Cancellation);
        await _world.PaymentMethods.AddMissingDefaultsAsync(Cancellation);

        var methods = await _world.PaymentMethods.ListAsync(Cancellation);

        Assert.Equal(["Bank transfer", "Cash", "Cheque", "M-Pesa"], methods.Select(method => method.Name));
        Assert.Equal(["Cash"], methods.Where(method => !method.RequiresReference).Select(method => method.Name));
    }

    [Fact]
    public async Task A_method_can_be_added_changed_and_turned_off()
    {
        var added = (await _world.PaymentMethods.CreateAsync(Paybill, Cancellation)).Value;
        Assert.Equal(("PAYBILL", true), (added.Code, added.IsActive));

        var changed = (await _world.PaymentMethods.UpdateAsync(
            added.Id, new PaymentMethodRequest { Name = "Old paybill", Instructions = " ", IsActive = false }, Cancellation)).Value;

        Assert.Equal(new PaymentMethodResponse(added.Id, "PAYBILL", "Old paybill", PaymentMethodKind.MobileMoney, null, false, false), changed);
        Assert.Contains(changed, await _world.PaymentMethods.ListAsync(Cancellation));
    }

    [Fact]
    public async Task Mistakes_are_named_and_a_code_is_used_once()
    {
        Expect.Invalid(await _world.PaymentMethods.CreateAsync(new NewPaymentMethodRequest(), Cancellation), "Code", "Name", "Kind");
        Expect.Invalid(await _world.PaymentMethods.CreateAsync(Paybill with { Code = "a b", Instructions = new string('x', 501) }, Cancellation), "Code", "Instructions");
        await _world.PaymentMethods.CreateAsync(Paybill, Cancellation);
        Expect.Fails(await _world.PaymentMethods.CreateAsync(Paybill, Cancellation), "payment_method.duplicate_code");
    }

    [Fact]
    public async Task Each_organization_has_its_own_methods()
    {
        var method = (await _world.PaymentMethods.CreateAsync(Paybill, Cancellation)).Value;

        _world.Organization.Id = 2;

        Assert.Empty(await _world.PaymentMethods.ListAsync(Cancellation));
        Expect.Fails(await _world.PaymentMethods.UpdateAsync(method.Id, Paybill, Cancellation), "payment_method.not_found");
    }
}
