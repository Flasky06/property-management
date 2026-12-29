using System.Text.RegularExpressions;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>Lets each organization set up its own utilities and other charges, and how each one works.</summary>
public interface IChargeTypeService
{
    Task<IReadOnlyList<ChargeTypeResponse>> ListAsync(CancellationToken cancellationToken);

    Task<Result<ChargeTypeResponse>> CreateAsync(NewChargeTypeRequest request, CancellationToken cancellationToken);

    /// <summary>Changes how a charge works from now on. Signed leases keep what they were signed with.</summary>
    Task<Result<ChargeTypeResponse>> UpdateAsync(Guid chargeTypeId, ChargeTypeRequest request, CancellationToken cancellationToken);

    /// <summary>Gives the organization the standard charges it does not have yet. Safe to run again.</summary>
    Task AddMissingDefaultsAsync(CancellationToken cancellationToken);
}

public sealed partial class ChargeTypeService(
    IChargeTypeRepository chargeTypes,
    IListPriceRepository prices,
    ICurrentOrganization organization) : IChargeTypeService
{
    private static readonly (string Code, string Name, ChargeCategory Category, BillingTiming Timing, string? MeteredIn)[] Defaults =
    [
        ("BASE_RENT", "Rent", ChargeCategory.BaseRent, BillingTiming.Advance, null),
        ("SECURITY_DEPOSIT", "Security deposit", ChargeCategory.SecurityDeposit, BillingTiming.Advance, null),
        ("SERVICE_CHARGE", "Service charge", ChargeCategory.ServiceCharge, BillingTiming.Advance, null),
        ("WATER", "Water", ChargeCategory.Utility, BillingTiming.Arrears, "m³"),
        ("ELECTRICITY", "Electricity", ChargeCategory.Utility, BillingTiming.Arrears, "kWh"),
        ("GARBAGE", "Garbage collection", ChargeCategory.Utility, BillingTiming.Advance, null),
        ("SEWER", "Sewer", ChargeCategory.Utility, BillingTiming.Advance, null),
        ("PARKING", "Parking", ChargeCategory.Parking, BillingTiming.Advance, null),
        ("MAINTENANCE", "Maintenance", ChargeCategory.Maintenance, BillingTiming.Arrears, null),
        ("OTHER", "Other charge", ChargeCategory.Other, BillingTiming.Advance, null),
    ];

    public async Task<IReadOnlyList<ChargeTypeResponse>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await chargeTypes.ListAsync(cancellationToken))
            .OrderBy(chargeType => chargeType.Category)
            .ThenBy(chargeType => chargeType.Name)
            .Select(ChargeTypeResponse.From)];

    public async Task<Result<ChargeTypeResponse>> CreateAsync(NewChargeTypeRequest request, CancellationToken cancellationToken)
    {
        var check = new Validation();
        var code = check.Required(nameof(request.Code), request.Code, 50).ToUpperInvariant();
        check.Check(code.Length == 0 || CodePattern().IsMatch(code), nameof(request.Code), "Use letters, digits and underscores.");
        var category = check.RequiredChoice(nameof(request.Category), request.Category);
        check.Check(
            request.Category is null || !IsBuiltIn(category),
            nameof(request.Category), "Your organization already has rent and a security deposit. Change those instead.");
        var chargeType = new ChargeType { OrganizationId = organization.Id, Code = code, Category = category };
        Apply(check, chargeType, request);
        if (check.Failed)
        {
            return check.ToError();
        }

        if ((await chargeTypes.ListAsync(cancellationToken)).Any(existing => existing.Code == code))
        {
            return Error.Conflict("charge_type.duplicate_code", $"Another charge already uses the code {code}.");
        }

        await chargeTypes.SaveAsync(chargeType, cancellationToken);
        return ChargeTypeResponse.From(chargeType);
    }

    public async Task<Result<ChargeTypeResponse>> UpdateAsync(
        Guid chargeTypeId, ChargeTypeRequest request, CancellationToken cancellationToken)
    {
        if (await chargeTypes.FindAsync(chargeTypeId, cancellationToken) is not { } chargeType)
        {
            return Error.NotFound("charge_type.not_found", "This charge was not found.");
        }

        if (chargeType.ChangedSince(request.Version))
        {
            return Versions.Changed;
        }

        var (calculation, unitOfMeasure) = (chargeType.Calculation, chargeType.UnitOfMeasure);
        var check = new Validation();
        Apply(check, chargeType, request);
        if (check.Failed)
        {
            return check.ToError();
        }

        // 500 a month and 500 per kWh are very different prices.
        if ((chargeType.Calculation, chargeType.UnitOfMeasure) != (calculation, unitOfMeasure)
            && await prices.ExistForChargeAsync(chargeType.Id, cancellationToken))
        {
            return Error.Conflict(
                "charge_type.has_prices", "Prices were already set for this charge, and this would change what they mean. Add a new charge instead.");
        }

        await chargeTypes.SaveAsync(chargeType, cancellationToken);
        return ChargeTypeResponse.From(chargeType);
    }

    public async Task AddMissingDefaultsAsync(CancellationToken cancellationToken)
    {
        var existing = (await chargeTypes.ListAsync(cancellationToken)).Select(chargeType => chargeType.Code).ToHashSet();

        foreach (var (code, name, category, timing, meteredIn) in Defaults.Where(chargeType => !existing.Contains(chargeType.Code)))
        {
            await chargeTypes.SaveAsync(
                new ChargeType
                {
                    OrganizationId = organization.Id,
                    Code = code,
                    Name = name,
                    Category = category,
                    BillingTiming = timing,
                    Calculation = meteredIn is null ? ChargeCalculation.Fixed : ChargeCalculation.Usage,
                    UnitOfMeasure = meteredIn,
                },
                cancellationToken);
        }
    }

    private static void Apply(Validation check, ChargeType chargeType, ChargeTypeRequest request)
    {
        chargeType.Name = check.Required(nameof(request.Name), request.Name, 100);
        chargeType.BillingTiming = check.RequiredChoice(nameof(request.BillingTiming), request.BillingTiming);
        chargeType.Calculation = check.RequiredChoice(nameof(request.Calculation), request.Calculation);
        chargeType.IsActive = request.IsActive;

        var isMetered = request.Calculation == ChargeCalculation.Usage;
        chargeType.UnitOfMeasure = isMetered
            ? check.Required(nameof(request.UnitOfMeasure), request.UnitOfMeasure, 20)
            : check.Optional(nameof(request.UnitOfMeasure), request.UnitOfMeasure, 20);
        check.Check(
            isMetered || chargeType.UnitOfMeasure is null, nameof(request.UnitOfMeasure), "Only a charge that follows usage has a unit of measure.");

        if (IsBuiltIn(chargeType.Category))
        {
            check.Check(request.IsActive, nameof(request.IsActive), "Rent and the security deposit cannot be turned off.");
            check.Check(!isMetered, nameof(request.Calculation), "Rent and the security deposit do not follow a meter.");
        }

        check.Check(
            chargeType.Category != ChargeCategory.SecurityDeposit || request.BillingTiming != BillingTiming.Arrears,
            nameof(request.BillingTiming), "A security deposit is paid in advance.");
    }

    private static bool IsBuiltIn(ChargeCategory category) => category is ChargeCategory.BaseRent or ChargeCategory.SecurityDeposit;

    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9_]*\z")]
    private static partial Regex CodePattern();
}
