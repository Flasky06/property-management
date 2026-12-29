using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;
using static PropertyManagement.Services.InvariantText;

namespace PropertyManagement.Services;

/// <summary>Checks what was entered for a lease, and copies in names and prices so that later changes do not reach it.</summary>
public sealed class LeaseTermsReader(
    IPartyRepository parties,
    IUnitRepository units,
    IChargeTypeRepository chargeTypes,
    IListPriceService prices,
    ICurrentOrganization organization)
{
    /// <summary>Returns the rooms and the property they are all in.</summary>
    public async Task<(Guid PropertyId, List<LeasedUnit> Units)> ReadUnitsAsync(
        Validation check, IReadOnlyList<LeaseUnitRequest>? requested, CancellationToken cancellationToken)
    {
        check.Check(requested is { Count: > 0 and <= 50 }, nameof(LeaseRequest.Units), "Choose at least one room.");
        check.Check(
            requested is null || requested.Distinct().Count() == requested.Count, nameof(LeaseRequest.Units), "The same room is listed twice.");

        Guid? propertyId = null;
        List<LeasedUnit> found = [];
        for (var index = 0; index < requested?.Count; index++)
        {
            var (unitId, unitSpaceId) = requested[index];
            var field = $"{nameof(LeaseRequest.Units)}[{index}]";
            if (await units.FindAsync(unitId, cancellationToken) is not { OperationalStatus: not OperationalStatus.Retired } unit)
            {
                check.Add($"{field}.UnitId", "Choose a room that is not retired.");
                continue;
            }

            propertyId ??= unit.PropertyId;
            check.Check(unit.PropertyId == propertyId, $"{field}.UnitId", "Every room in a lease must be in the same property.");
            var space = unit.Spaces.Find(candidate => candidate.Id == unitSpaceId && candidate.OperationalStatus != OperationalStatus.Retired);
            check.Check(
                unit.LettingMode == LettingMode.BySpace ? space is not null : unitSpaceId is null,
                $"{field}.UnitSpaceId",
                unit.LettingMode == LettingMode.BySpace ? $"{unit.UnitNumber} is let by bed. Choose one." : $"{unit.UnitNumber} is let as a whole. Leave this empty.");
            found.Add(new LeasedUnit(unitId, unitSpaceId, space is null ? unit.UnitNumber : $"{unit.UnitNumber} / {space.Label}"));
        }

        return (propertyId.GetValueOrDefault(), found);
    }

    public async Task<List<LeaseTenant>> ReadTenantsAsync(
        Validation check, IReadOnlyList<Guid>? tenantIds, CancellationToken cancellationToken)
    {
        const string Field = nameof(LeaseTermsRequest.TenantIds);
        check.Check(tenantIds is { Count: > 0 and <= 20 }, Field, "Choose at least one tenant.");
        check.Check(tenantIds is null || tenantIds.Distinct().Count() == tenantIds.Count, Field, "The same tenant is listed twice.");

        List<LeaseTenant> found = [];
        foreach (var tenantId in tenantIds ?? [])
        {
            if (await parties.FindAsync(tenantId, cancellationToken) is { Status: RecordStatus.Active } party && party.Roles.Contains(PartyRole.Tenant))
            {
                found.Add(new LeaseTenant(party.Id, party.DisplayName));
            }
            else
            {
                check.Add(Field, "Choose people or companies that are recorded as tenants.");
            }
        }

        return found;
    }

    public async Task<LeaseTerms> ReadTermsAsync(
        Validation check, LeaseTermsRequest request, int version, DateOnly effectiveFrom, string? reason, List<LeaseCharge> charges, CancellationToken cancellationToken)
    {
        check.Check(!(request.EndsOn < effectiveFrom), nameof(request.EndsOn), "The end cannot be before the start.");
        check.Check(request.DueDay is >= 1 and <= 28, nameof(request.DueDay), "Enter a day from 1 to 28, so that every month has it.");
        return new LeaseTerms
        {
            Version = version,
            EffectiveFrom = effectiveFrom,
            Reason = reason,
            Tenants = await ReadTenantsAsync(check, request.TenantIds, cancellationToken),
            EndsOn = request.EndsOn,
            DueDay = request.DueDay.GetValueOrDefault(),
            Charges = charges,
            ChargePartMonthsInFull = request.ChargePartMonthsInFull,
            LatePenalty = ReadPenalty(check, request.LatePenalty),
            RentIncrease = ReadIncrease(check, request.RentIncrease, effectiveFrom),
            Notes = check.Optional(nameof(request.Notes), request.Notes, 2000),
        };
    }

    /// <param name="current">The lease's charges before a change. One of these may stay even if it was turned off since.</param>
    public async Task<List<LeaseCharge>> ReadChargesAsync(
        Validation check, IReadOnlyList<LeaseChargeRequest>? requested, IReadOnlyList<LeaseCharge> current, CancellationToken cancellationToken)
    {
        const string Field = nameof(LeaseTermsRequest.Charges);
        check.Check(requested is not null, Field, "Enter what the tenant pays.");
        check.Check(
            requested is null || requested.DistinctBy(charge => charge.ChargeTypeId).Count() == requested.Count, Field, "The same charge is listed twice.");

        var known = (await chargeTypes.ListAsync(cancellationToken)).ToDictionary(chargeType => chargeType.Id);
        List<LeaseCharge> charges = [];
        for (var index = 0; index < requested?.Count; index++)
        {
            var (chargeTypeId, amount, everyMonths) = requested[index];
            var prefix = $"{Field}[{index}].";
            if (known.GetValueOrDefault(chargeTypeId) is not { } chargeType
                || (!chargeType.IsActive && !current.Any(charge => charge.ChargeTypeId == chargeTypeId)))
            {
                check.Add(prefix + "ChargeTypeId", "Choose one of the organization's active charges.");
                continue;
            }

            var isRent = chargeType.Category == ChargeCategory.BaseRent;
            check.Check(
                amount is < Money.Limit && (isRent ? amount > 0 : amount >= 0),
                prefix + "Amount", isRent ? "Enter a rent above zero." : "Enter an amount of zero or more.");
            check.Check(amount is null || decimal.Round(amount.Value, 4) == amount, prefix + "Amount", "Use four decimal places or fewer.");
            check.Check(everyMonths is null or (>= 1 and <= 120), prefix + "EveryMonths", "Enter a number from 1 to 120.");
            check.Check(!isRent || everyMonths is not null, prefix + "EveryMonths", "Enter how many months each rent payment covers.");
            var isRepeated = !chargeType.IsMetered && chargeType.Category != ChargeCategory.SecurityDeposit;
            check.Check(
                isRepeated || everyMonths is null, prefix + "EveryMonths", "Leave this empty for a deposit or a charge that follows a meter.");
            charges.Add(ToCharge(chargeType, amount.GetValueOrDefault(), everyMonths));
        }

        check.Check(
            check.Failed || charges.Exists(charge => charge.Category == ChargeCategory.BaseRent), Field, "A lease needs a rent.");
        return InOrder(charges);
    }

    /// <summary>
    /// Fills in the charges from the price list. Amounts for several rooms are added together, and a price per square
    /// metre is multiplied by the area.
    /// </summary>
    public async Task<(List<LeaseCharge> Charges, string? CurrencyCode)> ReadPriceListAsync(
        Validation check, IReadOnlyList<LeasedUnit> rooms, DateOnly onDay, CancellationToken cancellationToken)
    {
        const string Field = nameof(LeaseTermsRequest.Charges);
        var known = (await chargeTypes.ListAsync(cancellationToken)).ToDictionary(chargeType => chargeType.Id);
        List<LeaseCharge> perRoom = [];
        HashSet<string> currencies = [];
        foreach (var room in rooms)
        {
            var area = (await units.FindAsync(room.UnitId, cancellationToken))!.AreaSqm;
            foreach (var price in (await prices.GetForUnitAsync(room.UnitId, onDay, cancellationToken)).Value.Where(price => price.Amount > 0))
            {
                var chargeType = known[price.ChargeTypeId];
                var isPerArea = chargeType.Calculation == ChargeCalculation.PerArea;
                check.Check(!isPerArea || area is not null, Field, $"{chargeType.Name} is priced by area, but {room.Name} has no area. Enter it first.");
                check.Check(price.IntervalUnit != IntervalUnit.Week, Field, $"{chargeType.Name} is priced by the week. Enter its monthly amount here.");
                var isMetered = chargeType.IsMetered;
                currencies.Add(price.CurrencyCode);
                perRoom.Add(ToCharge(
                    chargeType,
                    isPerArea ? Money.Round(price.Amount * area.GetValueOrDefault()) : price.Amount,
                    isMetered ? null : price.IntervalUnit == IntervalUnit.Year ? price.IntervalCount * 12 : price.IntervalCount));
            }
        }

        List<LeaseCharge> charges = [];
        foreach (var group in perRoom.GroupBy(charge => charge.ChargeTypeId))
        {
            var first = group.First();
            check.Check(
                group.All(charge => charge.EveryMonths == first.EveryMonths && (first.UnitOfMeasure is null || charge.Amount == first.Amount)),
                Field, $"The rooms have different prices for {first.Name}. Enter the charges here.");
            charges.Add(first.UnitOfMeasure is null ? first with { Amount = group.Sum(charge => charge.Amount) } : first);
        }

        check.Check(currencies.Count <= 1, Field, "The rooms are priced in different currencies. Enter the charges here.");
        check.Check(
            check.Failed || charges.Exists(charge => charge is { Category: ChargeCategory.BaseRent, EveryMonths: not null }),
            Field, Text($"There is no regular rent in the price list on {onDay:d MMMM yyyy}. Set one, or enter the charges here."));
        return (InOrder(charges), currencies.FirstOrDefault());
    }

    public string ReadCurrency(Validation check, string? requested, string? fromPriceList)
    {
        var code = Currencies.Read(check, nameof(LeaseRequest.CurrencyCode), requested, fromPriceList ?? organization.CurrencyCode);
        check.Check(
            fromPriceList is null || code == fromPriceList, nameof(LeaseRequest.CurrencyCode), $"The price list is in {fromPriceList}. Enter the charges here to use another.");
        return code;
    }

    private static LatePenalty? ReadPenalty(Validation check, LatePenaltyRequest? request)
    {
        if (request is null)
        {
            return null;
        }

        const string Prefix = nameof(LeaseTermsRequest.LatePenalty) + ".";
        check.Check(request.GraceDays is >= 0 and <= 90, Prefix + nameof(request.GraceDays), "Enter a number from 0 to 90.");
        var (kind, value) = ReadAdjustment(check, Prefix, request.Kind, request.Value);
        return new LatePenalty(kind, value, request.GraceDays);
    }

    private static RentIncrease? ReadIncrease(Validation check, RentIncreaseRequest? request, DateOnly effectiveFrom)
    {
        if (request is null)
        {
            return null;
        }

        const string Prefix = nameof(LeaseTermsRequest.RentIncrease) + ".";
        check.Check(request.NextOn > effectiveFrom, Prefix + nameof(request.NextOn), "Enter a day after these terms start.");
        check.Check(request.EveryMonths is null or (>= 1 and <= 120), Prefix + nameof(request.EveryMonths), "Enter a number from 1 to 120.");
        var (kind, value) = ReadAdjustment(check, Prefix, request.Kind, request.Value);
        return new RentIncrease(kind, value, request.NextOn.GetValueOrDefault(), request.EveryMonths);
    }

    private static (AdjustmentKind Kind, decimal Value) ReadAdjustment(Validation check, string prefix, AdjustmentKind? kind, decimal? value)
    {
        check.Check(
            value > 0 && value < (kind == AdjustmentKind.Percentage ? 100.01m : Money.Limit),
            prefix + "Value", kind == AdjustmentKind.Percentage ? "Enter a percentage above 0 and up to 100." : "Enter an amount above zero.");
        check.Check(value is null || decimal.Round(value.Value, 2) == value, prefix + "Value", "Use two decimal places or fewer.");
        return (check.RequiredChoice(prefix + "Kind", kind), value.GetValueOrDefault());
    }

    private static LeaseCharge ToCharge(ChargeType chargeType, decimal amount, int? everyMonths) => new(
        chargeType.Id, chargeType.Name, chargeType.Category, chargeType.BillingTiming, amount, everyMonths, chargeType.UnitOfMeasure);

    private static List<LeaseCharge> InOrder(List<LeaseCharge> charges) => [.. charges.OrderBy(charge => charge.Category).ThenBy(charge => charge.Name)];
}
