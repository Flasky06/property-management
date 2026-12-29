using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;
using static PropertyManagement.Services.InvariantText;

namespace PropertyManagement.Services;

/// <summary>
/// Records money received from tenants. A payment belongs to a lease, not to one invoice: it settles the oldest charge
/// first, and anything left over waits for the next invoice.
/// </summary>
public interface IPaymentService
{
    Task<Result<PaymentResponse>> CreateAsync(Guid leaseId, PaymentRequest request, CancellationToken cancellationToken);

    /// <summary>For a mistake or a bounced cheque. The invoices it had settled are owed again.</summary>
    Task<Result<PaymentResponse>> VoidAsync(Guid paymentId, string? reason, CancellationToken cancellationToken);

    Task<Result<PaymentResponse>> GetAsync(Guid paymentId, CancellationToken cancellationToken);

    Task<Page<PaymentResponse>> SearchAsync(PaymentSearch search, PageRequest page, CancellationToken cancellationToken);
}

public sealed class PaymentService(
    IPaymentRepository payments,
    IPaymentMethodRepository methods,
    ILeaseRepository leases,
    LeaseAccountReader accounts,
    ICurrentOrganization organization,
    Voiding voiding,
    TimeProvider clock) : IPaymentService
{
    private static readonly Error NotFound = Error.NotFound("payment.not_found", "This payment was not found.");

    public async Task<Result<PaymentResponse>> CreateAsync(Guid leaseId, PaymentRequest request, CancellationToken cancellationToken)
    {
        var found = await leases.FindSignedAsync(leaseId, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        var lease = found.Value;
        var method = await methods.FindAsync(request.PaymentMethodId, cancellationToken);
        var check = new Validation();
        var amount = check.Amount(nameof(request.Amount), request.Amount);
        check.Required(nameof(request.PaidOn), request.PaidOn);
        check.Check(!(request.PaidOn > organization.Today), nameof(request.PaidOn), "This day has not come yet.");
        check.Check(
            !(request.PaidOn < lease.StartsOn.AddYears(-1)), nameof(request.PaidOn),
            Text($"This is more than a year before the lease starts, on {lease.StartsOn:d MMMM yyyy}. Check the year."));
        check.Check(method is { IsActive: true }, nameof(request.PaymentMethodId), "Choose one of the active payment methods.");
        var transactionCode = check.Optional(nameof(request.TransactionCode), request.TransactionCode, 100);
        check.Check(
            transactionCode is not null || method is not { RequiresReference: true },
            nameof(request.TransactionCode), $"Enter the transaction code. {method?.Name} payments need one.");
        var note = check.Optional(nameof(request.Note), request.Note, 500);
        if (check.Failed)
        {
            return check.ToError();
        }

        var payment = new Payment
        {
            OrganizationId = organization.Id,
            LeaseId = leaseId,
            LeaseReference = lease.Reference!,
            PropertyId = lease.PropertyId,
            Rooms = lease.Units.ConvertAll(unit => unit.Name),
            Tenants = lease.GetTermsOn(request.PaidOn!.Value).Tenants,
            PaymentMethodId = method!.Id,
            MethodName = method.Name,
            TransactionCode = transactionCode,
            Amount = amount,
            CurrencyCode = lease.CurrencyCode,
            PaidOn = request.PaidOn.Value,
            Note = note,
            CreatedAt = clock.GetUtcNow(),
        };
        return await payments.AddUnlessRecordedAsync(payment, request.AllowSimilar, cancellationToken) is { } recorded
            ? AlreadyRecorded(recorded)
            : await DescribeAsync(payment, cancellationToken);
    }

    public async Task<Result<PaymentResponse>> VoidAsync(Guid paymentId, string? reason, CancellationToken cancellationToken)
    {
        if (await payments.FindAsync(paymentId, cancellationToken) is not { } payment)
        {
            return NotFound;
        }

        if (payment.Voided is not null)
        {
            return Error.Conflict("payment.already_voided", "This payment is void.");
        }

        if (voiding.Apply(payment, reason) is { } problem)
        {
            return problem;
        }

        await payments.SaveAsync(payment, cancellationToken);
        return await DescribeAsync(payment, cancellationToken);
    }

    public async Task<Result<PaymentResponse>> GetAsync(Guid paymentId, CancellationToken cancellationToken) =>
        await payments.FindAsync(paymentId, cancellationToken) is { } payment ? await DescribeAsync(payment, cancellationToken) : NotFound;

    public async Task<Page<PaymentResponse>> SearchAsync(PaymentSearch search, PageRequest page, CancellationToken cancellationToken)
    {
        var found = await payments.SearchAsync(search, page, cancellationToken);
        var byLease = await accounts.ReadAsync(found.Items.Select(payment => payment.LeaseId), cancellationToken);
        return found.Map(payment => PaymentResponse.From(payment, byLease[payment.LeaseId]));
    }

    private static Error AlreadyRecorded(Payment payment)
    {
        var details = Text($"{payment.Reference}: {payment.Amount:#,##0.##} {payment.CurrencyCode} for {payment.LeaseReference}, paid on {payment.PaidOn:d MMMM yyyy}");
        return payment.TransactionCode is { } code
            ? Error.Conflict("payment.code_already_used", $"{payment.MethodName} code {code} was already recorded as {details}.")
            : Error.Conflict("payment.similar_exists", $"The same payment is already there as {details}. If this is another one, confirm it with allowSimilar.");
    }

    private async Task<PaymentResponse> DescribeAsync(Payment payment, CancellationToken cancellationToken) =>
        PaymentResponse.From(payment, await accounts.ReadAsync(payment.LeaseId, cancellationToken));
}
