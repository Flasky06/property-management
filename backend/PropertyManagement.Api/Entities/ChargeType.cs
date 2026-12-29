namespace PropertyManagement.Entities;

/// <summary>
/// Something tenants pay for, such as rent, water or parking, and how it works. A lease copies these settings when
/// it is signed, so changing them later affects new leases only.
/// </summary>
public sealed class ChargeType : OrganizationEntity
{
    public required string Code { get; init; }

    public string Name { get; set; } = "";

    public required ChargeCategory Category { get; init; }

    public BillingTiming BillingTiming { get; set; }

    public ChargeCalculation Calculation { get; set; }

    /// <summary>What a meter counts, such as kWh. Set only when the charge follows usage.</summary>
    public string? UnitOfMeasure { get; set; }

    public bool IsActive { get; set; } = true;

    public bool IsMetered => Calculation == ChargeCalculation.Usage;
}
