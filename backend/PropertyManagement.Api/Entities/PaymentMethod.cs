namespace PropertyManagement.Entities;

/// <summary>A way tenants can pay this organization, such as its M-Pesa till or bank account.</summary>
public sealed class PaymentMethod : OrganizationEntity
{
    public required string Code { get; init; }

    public string Name { get; set; } = "";

    /// <summary>Cannot change, because payments already recorded with this method depend on it.</summary>
    public required PaymentMethodKind Kind { get; init; }

    /// <summary>What tenants are told, such as the paybill number and which account number to use.</summary>
    public string? Instructions { get; set; }

    /// <summary>Whether a payment must be recorded with a transaction code, such as the M-Pesa code.</summary>
    public bool RequiresReference { get; set; }

    public bool IsActive { get; set; } = true;
}
