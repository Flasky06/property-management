using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

public interface IListPriceService
{
    Task<Result<ListPriceResponse>> SetForCategoryAsync(Guid unitCategoryId, ListPriceRequest request, CancellationToken cancellationToken);

    /// <summary>Sets a price for one unit, used instead of its category's price for the same charge.</summary>
    Task<Result<ListPriceResponse>> SetForUnitAsync(Guid unitId, ListPriceRequest request, CancellationToken cancellationToken);

    Task<Result<ListPriceResponse>> EndAsync(Guid listPriceId, DateOnly lastDay, CancellationToken cancellationToken);

    /// <summary>Voids a price that has not started. The price before it then carries on.</summary>
    Task<Result<ListPriceResponse>> VoidAsync(Guid listPriceId, string? reason, CancellationToken cancellationToken);

    /// <summary>The prices a new lease on this unit would start from: its own, then its category's for any other charge.</summary>
    /// <param name="onDay">Today, if empty.</param>
    Task<Result<IReadOnlyList<ListPriceResponse>>> GetForUnitAsync(Guid unitId, DateOnly? onDay, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<ListPriceResponse>>> ListHistoryForCategoryAsync(Guid unitCategoryId, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<ListPriceResponse>>> ListHistoryForUnitAsync(Guid unitId, CancellationToken cancellationToken);
}

public sealed class ListPriceService(
    IListPriceRepository prices,
    IUnitCategoryRepository categories,
    IUnitRepository units,
    IPropertyRepository properties,
    IChargeTypeRepository chargeTypes,
    ICurrentOrganization organization,
    Voiding voiding) : IListPriceService
{
    private static readonly Error NotFound = Error.NotFound("list_price.not_found", "This price was not found.");

    private static readonly Error AlreadyVoided = Error.Conflict("list_price.already_voided", "This price is void.");

    public async Task<Result<ListPriceResponse>> SetForCategoryAsync(
        Guid unitCategoryId, ListPriceRequest request, CancellationToken cancellationToken)
    {
        if (await categories.FindAsync(unitCategoryId, cancellationToken) is not { } category)
        {
            return UnitCategoryService.NotFound;
        }

        return await properties.FindLockAsync(category.PropertyId, cancellationToken) is { } locked
            ? locked
            : await SetAsync(category.Id, unitId: null, category.LettingMode, request, cancellationToken);
    }

    public async Task<Result<ListPriceResponse>> SetForUnitAsync(
        Guid unitId, ListPriceRequest request, CancellationToken cancellationToken)
    {
        if (await units.FindAsync(unitId, cancellationToken) is not { } unit)
        {
            return UnitService.NotFound;
        }

        return await properties.FindLockAsync(unit.PropertyId, cancellationToken) is { } locked
            ? locked
            : await SetAsync(unitCategoryId: null, unit.Id, unit.LettingMode, request, cancellationToken);
    }

    public async Task<Result<ListPriceResponse>> EndAsync(Guid listPriceId, DateOnly lastDay, CancellationToken cancellationToken)
    {
        if (await prices.FindAsync(listPriceId, cancellationToken) is not { } price)
        {
            return NotFound;
        }

        if (price.Voided is not null)
        {
            return AlreadyVoided;
        }

        var check = new Validation();
        check.Check(lastDay >= price.EffectiveFrom, "LastDay", "The last day cannot be before the first.");
        if (check.Failed)
        {
            return check.ToError();
        }

        price.EffectiveTo = lastDay;
        await prices.SaveAsync(price, cancellationToken);
        return ListPriceResponse.From(price);
    }

    public async Task<Result<ListPriceResponse>> VoidAsync(Guid listPriceId, string? reason, CancellationToken cancellationToken)
    {
        if (await prices.FindAsync(listPriceId, cancellationToken) is not { } price)
        {
            return NotFound;
        }

        if (price.Voided is not null)
        {
            return AlreadyVoided;
        }

        if (price.EffectiveFrom <= organization.Today)
        {
            return Error.Conflict("list_price.already_started", "This price has already started. End it instead.");
        }

        if (voiding.Apply(price, reason) is { } problem)
        {
            return problem;
        }

        await prices.SaveAsync(price, cancellationToken);
        return ListPriceResponse.From(price);
    }

    public async Task<Result<IReadOnlyList<ListPriceResponse>>> GetForUnitAsync(
        Guid unitId, DateOnly? onDay, CancellationToken cancellationToken)
    {
        if (await units.FindAsync(unitId, cancellationToken) is not { } unit)
        {
            return UnitService.NotFound;
        }

        var day = onDay ?? organization.Today;
        var own = InEffect(await prices.ListForUnitAsync(unit.Id, cancellationToken), unit.LettingMode, day);
        var inherited = InEffect(await prices.ListForCategoryAsync(unit.UnitCategoryId, cancellationToken), unit.LettingMode, day)
            .ExceptBy(own.Select(price => price.ChargeTypeId), price => price.ChargeTypeId);

        return (ListPriceResponse[])
        [
            .. own.Select(price => ListPriceResponse.From(price)),
            .. inherited.Select(price => ListPriceResponse.From(price, isInherited: true)),
        ];
    }

    public async Task<Result<IReadOnlyList<ListPriceResponse>>> ListHistoryForCategoryAsync(
        Guid unitCategoryId, CancellationToken cancellationToken) =>
        await categories.FindAsync(unitCategoryId, cancellationToken) is null
            ? UnitCategoryService.NotFound
            : ToHistory(await prices.ListForCategoryAsync(unitCategoryId, cancellationToken));

    public async Task<Result<IReadOnlyList<ListPriceResponse>>> ListHistoryForUnitAsync(Guid unitId, CancellationToken cancellationToken) =>
        await units.FindAsync(unitId, cancellationToken) is null
            ? UnitService.NotFound
            : ToHistory(await prices.ListForUnitAsync(unitId, cancellationToken));

    private async Task<Result<ListPriceResponse>> SetAsync(
        Guid? unitCategoryId, Guid? unitId, LettingMode defaultLettingMode, ListPriceRequest request, CancellationToken cancellationToken)
    {
        var chargeType = await chargeTypes.FindAsync(request.ChargeTypeId, cancellationToken);

        var check = new Validation();
        check.Check(chargeType is { IsActive: true }, nameof(request.ChargeTypeId), "Choose one of the organization's active charges.");
        var lettingMode = check.RequiredChoice<LettingMode>(nameof(request.LettingMode), request.LettingMode ?? defaultLettingMode);
        check.Check(request.Amount is >= 0 and < Money.Limit, nameof(request.Amount), "Enter an amount of zero or more.");
        check.Check(
            request.Amount is null || decimal.Round(request.Amount.Value, 4) == request.Amount,
            nameof(request.Amount), "Use four decimal places or fewer.");
        var currencyCode = Currencies.Read(check, nameof(request.CurrencyCode), request.CurrencyCode, organization.CurrencyCode);
        check.Check(
            request.IntervalCount.HasValue == request.IntervalUnit.HasValue,
            nameof(request.IntervalCount), "Give both the number and the unit, or neither for a one-off charge.");
        check.Check(request.IntervalCount is null or (>= 1 and <= 120), nameof(request.IntervalCount), "Enter a number from 1 to 120.");
        if (request.IntervalUnit is not null)
        {
            check.RequiredChoice(nameof(request.IntervalUnit), request.IntervalUnit);
        }

        check.Check(
            chargeType?.Category != ChargeCategory.SecurityDeposit || request.IntervalCount is null,
            nameof(request.IntervalCount), "A security deposit is charged once.");
        check.Required(nameof(request.EffectiveFrom), request.EffectiveFrom);
        if (check.Failed)
        {
            return check.ToError();
        }

        var existing = unitId is null
            ? await prices.ListForCategoryAsync(unitCategoryId!.Value, cancellationToken)
            : await prices.ListForUnitAsync(unitId.Value, cancellationToken);
        if (existing.Any(price =>
            price.Voided is null
            && price.ChargeTypeId == request.ChargeTypeId
            && price.LettingMode == lettingMode
            && price.EffectiveFrom == request.EffectiveFrom))
        {
            return Error.Conflict("list_price.duplicate_start", "A price for this charge already starts on that day.");
        }

        var newPrice = new ListPrice
        {
            OrganizationId = organization.Id,
            UnitCategoryId = unitCategoryId,
            UnitId = unitId,
            ChargeTypeId = request.ChargeTypeId,
            LettingMode = lettingMode,
            Amount = request.Amount!.Value,
            CurrencyCode = currencyCode,
            IntervalCount = request.IntervalCount,
            IntervalUnit = request.IntervalUnit,
            EffectiveFrom = request.EffectiveFrom!.Value,
        };
        await prices.SaveAsync(newPrice, cancellationToken);
        return ListPriceResponse.From(newPrice);
    }

    /// <summary>
    /// For each charge, the latest price to have started. If that one has ended there is no price,
    /// rather than going back to an older one.
    /// </summary>
    private static List<ListPrice> InEffect(IReadOnlyList<ListPrice> prices, LettingMode lettingMode, DateOnly onDay) =>
        [.. prices
            .Where(price => price.Voided is null && price.LettingMode == lettingMode && price.EffectiveFrom <= onDay)
            .GroupBy(price => price.ChargeTypeId)
            .Select(charge => charge.MaxBy(price => price.EffectiveFrom)!)
            .Where(price => price.EffectiveTo is null || price.EffectiveTo >= onDay)];

    private static ListPriceResponse[] ToHistory(IReadOnlyList<ListPrice> prices) =>
        [.. prices.OrderBy(price => price.EffectiveFrom).Select(price => ListPriceResponse.From(price))];
}
