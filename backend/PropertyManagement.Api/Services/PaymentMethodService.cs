using System.Text.RegularExpressions;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>Lets each organization set up how its tenants can pay.</summary>
public interface IPaymentMethodService
{
    Task<IReadOnlyList<PaymentMethodResponse>> ListAsync(CancellationToken cancellationToken);

    Task<Result<PaymentMethodResponse>> CreateAsync(NewPaymentMethodRequest request, CancellationToken cancellationToken);

    /// <summary>The user trail keeps the old and new instructions, because a changed account number is a common fraud.</summary>
    Task<Result<PaymentMethodResponse>> UpdateAsync(Guid paymentMethodId, PaymentMethodRequest request, CancellationToken cancellationToken);

    /// <summary>Gives the organization the standard methods it does not have yet. Safe to run again.</summary>
    Task AddMissingDefaultsAsync(CancellationToken cancellationToken);
}

public sealed partial class PaymentMethodService(
    IPaymentMethodRepository methods,
    ICurrentOrganization organization) : IPaymentMethodService
{
    private static readonly (string Code, string Name, PaymentMethodKind Kind, bool RequiresReference)[] Defaults =
    [
        ("MPESA", "M-Pesa", PaymentMethodKind.MobileMoney, true),
        ("BANK_TRANSFER", "Bank transfer", PaymentMethodKind.BankTransfer, true),
        ("CHEQUE", "Cheque", PaymentMethodKind.Cheque, true),
        ("CASH", "Cash", PaymentMethodKind.Cash, false),
    ];

    public async Task<IReadOnlyList<PaymentMethodResponse>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await methods.ListAsync(cancellationToken)).OrderBy(method => method.Name).Select(PaymentMethodResponse.From)];

    public async Task<Result<PaymentMethodResponse>> CreateAsync(NewPaymentMethodRequest request, CancellationToken cancellationToken)
    {
        var check = new Validation();
        var code = check.Required(nameof(request.Code), request.Code, 50).ToUpperInvariant();
        check.Check(code.Length == 0 || CodePattern().IsMatch(code), nameof(request.Code), "Use letters, digits and underscores.");
        var method = new PaymentMethod
        {
            OrganizationId = organization.Id,
            Code = code,
            Kind = check.RequiredChoice(nameof(request.Kind), request.Kind),
        };
        Apply(check, method, request);
        if (check.Failed)
        {
            return check.ToError();
        }

        if ((await methods.ListAsync(cancellationToken)).Any(existing => existing.Code == code))
        {
            return Error.Conflict("payment_method.duplicate_code", $"Another payment method already uses the code {code}.");
        }

        await methods.SaveAsync(method, cancellationToken);
        return PaymentMethodResponse.From(method);
    }

    public async Task<Result<PaymentMethodResponse>> UpdateAsync(
        Guid paymentMethodId, PaymentMethodRequest request, CancellationToken cancellationToken)
    {
        if (await methods.FindAsync(paymentMethodId, cancellationToken) is not { } method)
        {
            return Error.NotFound("payment_method.not_found", "This payment method was not found.");
        }

        if (method.ChangedSince(request.Version))
        {
            return Versions.Changed;
        }

        var check = new Validation();
        Apply(check, method, request);
        if (check.Failed)
        {
            return check.ToError();
        }

        await methods.SaveAsync(method, cancellationToken);
        return PaymentMethodResponse.From(method);
    }

    public async Task AddMissingDefaultsAsync(CancellationToken cancellationToken)
    {
        var existing = (await methods.ListAsync(cancellationToken)).Select(method => method.Code).ToHashSet();

        foreach (var (code, name, kind, requiresReference) in Defaults.Where(method => !existing.Contains(method.Code)))
        {
            await methods.SaveAsync(
                new PaymentMethod { OrganizationId = organization.Id, Code = code, Name = name, Kind = kind, RequiresReference = requiresReference },
                cancellationToken);
        }
    }

    private static void Apply(Validation check, PaymentMethod method, PaymentMethodRequest request)
    {
        method.Name = check.Required(nameof(request.Name), request.Name, 100);
        method.Instructions = check.Optional(nameof(request.Instructions), request.Instructions, 500);
        method.RequiresReference = request.RequiresReference;
        method.IsActive = request.IsActive;
    }

    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9_]*\z")]
    private static partial Regex CodePattern();
}
