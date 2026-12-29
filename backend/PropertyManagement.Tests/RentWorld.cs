using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Tests;

/// <summary>Short ways to rent out rooms, invoice and pay, for the billing tests. Today is 15 January 2027.</summary>
internal sealed class RentWorld
{
    public static readonly DateOnly November = new(2026, 11, 1);
    public static readonly DateOnly December = new(2026, 12, 1);
    public static readonly DateOnly January = new(2027, 1, 1);
    public static readonly DateOnly February = new(2027, 2, 1);

    private int _properties;

    public TestWorld World { get; } = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>A signed lease for a new room, unless one is given. Rent is monthly unless it is in the charges.</summary>
    public async Task<LeaseResponse> LetAsync(
        DateOnly from, decimal rent = 15000, string tenant = "Jane", Guid? room = null, Guid? tenantId = null, bool inFull = false, params (string Code, decimal Amount, int? EveryMonths)[] charges)
    {
        await World.ChargeTypes.AddMissingDefaultsAsync(Cancellation);
        room ??= await AddRoomAsync();
        tenantId ??= (await World.AddPersonAsync(tenant, PartyRole.Tenant)).Id;
        var agreed = charges.Any(charge => charge.Code == "BASE_RENT") ? charges : [("BASE_RENT", rent, 1), .. charges];
        var draft = await World.Leases.CreateAsync(
            new LeaseRequest { Units = [new(room.Value)], TenantIds = [tenantId.Value], StartsOn = from, DueDay = 5, ChargePartMonthsInFull = inFull, Charges = await ChargesAsync(agreed) },
            Cancellation);
        return (await World.Leases.MarkSignedAsync(draft.Value.Id, null, Cancellation)).Value;
    }

    public async Task<Guid> AddRoomAsync(string name = "A1") =>
        (await World.AddUnitAsync(await World.AddCategoryAsync((await World.AddPropertyAsync($"P{++_properties}")).Id), name)).Id;

    public async Task<List<LeaseChargeRequest>> ChargesAsync(params (string Code, decimal Amount, int? EveryMonths)[] charges)
    {
        var known = (await World.ChargeTypes.ListAsync(Cancellation)).ToDictionary(charge => charge.Code, charge => charge.Id);
        return [.. charges.Select(charge => new LeaseChargeRequest(known[charge.Code], charge.Amount, charge.EveryMonths))];
    }

    public async Task<Result<LeaseResponse>> ChangeAsync(LeaseResponse lease, DateOnly from, params (string Code, decimal Amount, int? EveryMonths)[] charges) =>
        await World.Leases.ChangeAsync(
            lease.Id,
            new LeaseChangeRequest { EffectiveFrom = from, Reason = "Agreed", TenantIds = [lease.Terms.Tenants[0].PartyId], DueDay = 5, ChargePartMonthsInFull = lease.Terms.ChargePartMonthsInFull, Charges = await ChargesAsync(charges) },
            Cancellation);

    public Task<Result<LeaseResponse>> EndAsync(LeaseResponse lease, DateOnly lastDay) =>
        World.Leases.EndAsync(lease.Id, new EndLeaseRequest(lastDay), Cancellation);

    public async Task<Result<UtilityBillResponse>> BillAsync(LeaseResponse lease, string code, DateOnly month, decimal? reading = null, decimal? previous = null) =>
        await World.UtilityBills.CreateAsync(
            lease.Units[0].UnitId,
            new UtilityBillRequest { ChargeTypeId = (await ChargesAsync((code, 0, null)))[0].ChargeTypeId, Month = month, LeaseId = lease.Id, Reading = reading, PreviousReading = previous },
            Cancellation);

    public Task<Result<InvoiceResponse>> InvoiceAsync(LeaseResponse lease, DateOnly? month) =>
        World.Invoices.CreateAsync(lease.Id, new InvoiceRequest(month), Cancellation);

    public Task<Result<InvoiceResponse>> VoidAsync(InvoiceSummary invoice, string? reason = "Mistake") =>
        World.Invoices.VoidAsync(invoice.Id, reason, Cancellation);

    public async Task<InvoiceResponse> ShowAsync(InvoiceSummary invoice) => (await World.Invoices.GetAsync(invoice.Id, Cancellation)).Value;

    public async Task<PaymentRequest> PaymentAsync(decimal? amount, DateOnly? paidOn, string? code, string method = "MPESA")
    {
        await World.PaymentMethods.AddMissingDefaultsAsync(Cancellation);
        var methodId = (await World.PaymentMethods.ListAsync(Cancellation)).Single(existing => existing.Code == method).Id;
        return new PaymentRequest { Amount = amount, PaidOn = paidOn, PaymentMethodId = methodId, TransactionCode = code };
    }

    public async Task<Result<PaymentResponse>> PayAsync(LeaseResponse lease, decimal amount, DateOnly paidOn, string? code, string method = "MPESA") =>
        await World.Payments.CreateAsync(lease.Id, await PaymentAsync(amount, paidOn, code, method), Cancellation);

    public Task<Result<WriteOffResponse>> WriteOffAsync(LeaseResponse lease, decimal? amount, InvoiceSummary? invoice = null, string? reason = "Agreed when they left", bool allowSimilar = false) =>
        World.WriteOffs.CreateAsync(lease.Id, new WriteOffRequest { Amount = amount, InvoiceId = invoice?.Id, Reason = reason, AllowSimilar = allowSimilar }, Cancellation);

    public async Task<RentAccountResponse> AccountAsync(LeaseResponse lease) => (await World.Accounts.GetForLeaseAsync(lease.Id, Cancellation)).Value;
}
