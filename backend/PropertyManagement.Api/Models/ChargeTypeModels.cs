using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public record ChargeTypeRequest : EditRequest
{
    public string? Name { get; init; }

    /// <summary>Advance: paid before the period, like rent. Arrears: paid after it, like water.</summary>
    public BillingTiming? BillingTiming { get; init; }

    /// <summary>Fixed: the same amount each time. PerArea: a price per square metre. Usage: a price per unit on a meter.</summary>
    public ChargeCalculation? Calculation { get; init; }

    /// <summary>Required for Usage, such as m³ or kWh. Leave empty otherwise.</summary>
    public string? UnitOfMeasure { get; init; }

    /// <summary>Turn off to stop offering it. Prices and leases that have it keep it.</summary>
    public bool IsActive { get; init; } = true;
}

public sealed record NewChargeTypeRequest : ChargeTypeRequest
{
    public string? Code { get; init; }

    /// <summary>Any except BaseRent and SecurityDeposit, which every organization already has.</summary>
    public ChargeCategory? Category { get; init; }
}

public sealed record ChargeTypeResponse(
    Guid Id,
    string Code,
    string Name,
    ChargeCategory Category,
    BillingTiming BillingTiming,
    ChargeCalculation Calculation,
    string? UnitOfMeasure,
    bool IsActive) : EditableResponse
{
    public static ChargeTypeResponse From(ChargeType chargeType) => new(
        chargeType.Id,
        chargeType.Code,
        chargeType.Name,
        chargeType.Category,
        chargeType.BillingTiming,
        chargeType.Calculation,
        chargeType.UnitOfMeasure,
        chargeType.IsActive)
    {
        Version = chargeType.Version,
    };
}
