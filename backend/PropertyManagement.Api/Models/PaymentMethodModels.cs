using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public record PaymentMethodRequest : EditRequest
{
    public string? Name { get; init; }

    /// <summary>What tenants are told, such as the paybill number and which account number to use.</summary>
    public string? Instructions { get; init; }

    /// <summary>Whether a payment must be recorded with a transaction code, such as the M-Pesa code.</summary>
    public bool RequiresReference { get; init; }

    /// <summary>Turn off to stop offering it. Payments already made with it keep it.</summary>
    public bool IsActive { get; init; } = true;
}

public sealed record NewPaymentMethodRequest : PaymentMethodRequest
{
    public string? Code { get; init; }

    public PaymentMethodKind? Kind { get; init; }
}

public sealed record PaymentMethodResponse(
    Guid Id, string Code, string Name, PaymentMethodKind Kind, string? Instructions, bool RequiresReference, bool IsActive)
    : EditableResponse
{
    public static PaymentMethodResponse From(PaymentMethod method) =>
        new(method.Id, method.Code, method.Name, method.Kind, method.Instructions, method.RequiresReference, method.IsActive) { Version = method.Version };
}
