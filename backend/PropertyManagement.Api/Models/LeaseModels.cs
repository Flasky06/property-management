using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public record LeaseTermsRequest : EditRequest
{
    /// <summary>Everyone renting together. The first one receives the invoices.</summary>
    public IReadOnlyList<Guid>? TenantIds { get; init; }

    /// <summary>Leave empty if it runs until someone gives notice.</summary>
    public DateOnly? EndsOn { get; init; }

    /// <summary>The day of the month that payment is due, from 1 to 28.</summary>
    public int? DueDay { get; init; }

    /// <summary>What the tenant pays. For a new lease, leave this out to use the price list.</summary>
    public IReadOnlyList<LeaseChargeRequest>? Charges { get; init; }

    /// <summary>
    /// True if a month that is only partly rented costs the same as a full one. Otherwise the tenant pays for the days.
    /// </summary>
    public bool ChargePartMonthsInFull { get; init; }

    public LatePenaltyRequest? LatePenalty { get; init; }

    public RentIncreaseRequest? RentIncrease { get; init; }

    public string? Notes { get; init; }
}

public sealed record LeaseRequest : LeaseTermsRequest
{
    /// <summary>One or more rooms or beds in the same property.</summary>
    public IReadOnlyList<LeaseUnitRequest>? Units { get; init; }

    public DateOnly? StartsOn { get; init; }

    /// <summary>The currency of the price list if empty, or the organization's own.</summary>
    public string? CurrencyCode { get; init; }
}

/// <summary>The whole new terms, not only what changed.</summary>
public sealed record LeaseChangeRequest : LeaseTermsRequest
{
    /// <summary>From the first day of this month onwards.</summary>
    public DateOnly? EffectiveFrom { get; init; }

    /// <summary>Such as "Renewed for a year".</summary>
    public string? Reason { get; init; }

    /// <summary>Today if empty.</summary>
    public DateOnly? SignedOn { get; init; }
}

/// <param name="UnitSpaceId">Needed if the room is let by bed. Otherwise leave it empty.</param>
public sealed record LeaseUnitRequest(Guid UnitId, Guid? UnitSpaceId = null);

/// <param name="Amount">For each payment, or for each unit used if the charge follows a meter.</param>
/// <param name="EveryMonths">1 is monthly, 3 is quarterly. Leave empty if it is paid once or follows a meter.</param>
public sealed record LeaseChargeRequest(Guid ChargeTypeId, decimal? Amount, int? EveryMonths = null);

/// <param name="Value">A percentage of what is overdue, or an amount.</param>
/// <param name="GraceDays">Days after the due day before it applies.</param>
public sealed record LatePenaltyRequest(AdjustmentKind? Kind, decimal? Value, int GraceDays = 0);

/// <param name="Value">A percentage of the current rent, or an amount.</param>
/// <param name="EveryMonths">12 is yearly. Leave empty if it happens once.</param>
public sealed record RentIncreaseRequest(AdjustmentKind? Kind, decimal? Value, DateOnly? NextOn, int? EveryMonths = null);

/// <param name="SignedOn">The date on the paper. Today if empty.</param>
public sealed record SignLeaseRequest(DateOnly? SignedOn = null) : EditRequest;

public sealed record EndLeaseRequest(DateOnly? LastDay, string? Reason = null) : EditRequest;

public sealed record RentIncreaseDecision : EditRequest
{
    /// <summary>False keeps the rent as it is until the next increase.</summary>
    public required bool Approve { get; init; }

    public string? Note { get; init; }
}

public sealed record LeaseSearch(
    Guid? PropertyId = null, Guid? UnitId = null, Guid? TenantId = null, LeaseStatus? Status = null, bool IncludeVoided = false);

/// <summary>For lists.</summary>
/// <param name="IsPastEndDate">The agreed end has passed and the tenant is still there: renew it or end it.</param>
public sealed record LeaseSummary(
    Guid Id,
    string? Number,
    LeaseStatus Status,
    Guid PropertyId,
    IReadOnlyList<string> Rooms,
    IReadOnlyList<string> Tenants,
    DateOnly StartsOn,
    DateOnly? EndsOn,
    DateOnly? LastDay,
    bool IsPastEndDate,
    decimal Rent,
    int RentEveryMonths,
    string CurrencyCode)
{
    public static LeaseSummary From(Lease lease, DateOnly today)
    {
        var terms = lease.GetTermsOn(today);
        var status = lease.GetStatus(today);
        return new(
            lease.Id,
            lease.Reference,
            status,
            lease.PropertyId,
            [.. lease.Units.Select(unit => unit.Name)],
            [.. terms.Tenants.Select(tenant => tenant.Name)],
            lease.StartsOn,
            terms.EndsOn,
            lease.LastDay,
            status == LeaseStatus.Active && terms.EndsOn < today,
            terms.GetRent().Amount,
            terms.GetRent().EveryMonths!.Value,
            lease.CurrencyCode);
    }
}

/// <param name="Terms">What applies today, or from the start if it has not started.</param>
/// <param name="LastDay">Set once the lease has ended or notice was given.</param>
/// <param name="NextRentIncrease">What the contract says comes next. It applies only if someone approves it.</param>
/// <param name="History">Every version, newest first, with changes still to come and voided ones.</param>
public sealed record LeaseResponse(
    Guid Id,
    string? Number,
    LeaseStatus Status,
    Guid PropertyId,
    IReadOnlyList<LeasedUnitResponse> Units,
    DateOnly StartsOn,
    DateOnly? SignedOn,
    DateOnly? LastDay,
    string? EndReason,
    bool IsPastEndDate,
    string CurrencyCode,
    LeaseTermsResponse Terms,
    NextRentIncreaseResponse? NextRentIncrease,
    IReadOnlyList<LeaseTermsResponse> History,
    VoidedResponse? Voided) : EditableResponse
{
    public static LeaseResponse From(Lease lease, DateOnly today)
    {
        var summary = LeaseSummary.From(lease, today);
        return new(
            lease.Id,
            lease.Reference,
            summary.Status,
            lease.PropertyId,
            [.. lease.Units.Select(unit => new LeasedUnitResponse(unit.UnitId, unit.UnitSpaceId, unit.Name))],
            lease.StartsOn,
            lease.SignedOn,
            lease.LastDay,
            lease.EndReason,
            summary.IsPastEndDate,
            lease.CurrencyCode,
            LeaseTermsResponse.From(lease.GetTermsOn(today)),
            lease.IsOpenOn(today) ? NextRentIncreaseResponse.From(lease.GetLatestTerms()) : null,
            [.. lease.Terms.Select(LeaseTermsResponse.From).Reverse()],
            VoidedResponse.From(lease.Voided))
        {
            Version = lease.Version,
        };
    }
}

public sealed record LeasedUnitResponse(Guid UnitId, Guid? UnitSpaceId, string Name);

public sealed record LeaseTermsResponse(
    int Version,
    DateOnly EffectiveFrom,
    DateOnly? SignedOn,
    string? Reason,
    IReadOnlyList<LeaseTenantResponse> Tenants,
    DateOnly? EndsOn,
    int DueDay,
    IReadOnlyList<LeaseChargeResponse> Charges,
    bool ChargePartMonthsInFull,
    LatePenaltyResponse? LatePenalty,
    RentIncreaseResponse? RentIncrease,
    string? Notes,
    VoidedResponse? Voided)
{
    public static LeaseTermsResponse From(LeaseTerms terms) => new(
        terms.Version,
        terms.EffectiveFrom,
        terms.SignedOn,
        terms.Reason,
        [.. terms.Tenants.Select(tenant => new LeaseTenantResponse(tenant.PartyId, tenant.Name))],
        terms.EndsOn,
        terms.DueDay,
        [.. terms.Charges.Select(charge => new LeaseChargeResponse(
            charge.ChargeTypeId, charge.Name, charge.Category, charge.BillingTiming, charge.Amount, charge.EveryMonths, charge.UnitOfMeasure))],
        terms.ChargePartMonthsInFull,
        terms.LatePenalty is { } penalty ? new(penalty.Kind, penalty.Value, penalty.GraceDays) : null,
        terms.RentIncrease is { } increase ? new(increase.Kind, increase.Value, increase.NextOn, increase.EveryMonths) : null,
        terms.Notes,
        VoidedResponse.From(terms.Voided));
}

public sealed record LeaseTenantResponse(Guid PartyId, string Name);

/// <param name="Amount">For each payment, or for each unit used if UnitOfMeasure is set.</param>
/// <param name="EveryMonths">Empty if it is paid once or follows a meter.</param>
public sealed record LeaseChargeResponse(
    Guid ChargeTypeId, string Name, ChargeCategory Category, BillingTiming BillingTiming, decimal Amount, int? EveryMonths, string? UnitOfMeasure);

public sealed record LatePenaltyResponse(AdjustmentKind Kind, decimal Value, int GraceDays);

public sealed record RentIncreaseResponse(AdjustmentKind Kind, decimal Value, DateOnly NextOn, int? EveryMonths);

public sealed record NextRentIncreaseResponse(DateOnly On, decimal CurrentRent, decimal NewRent)
{
    public static NextRentIncreaseResponse? From(LeaseTerms terms) => terms.RentIncrease is { } increase
        ? new(increase.NextOn, terms.GetRent().Amount, increase.ApplyTo(terms.GetRent().Amount))
        : null;
}

public sealed record OccupancyResponse(DateOnly OnDay, int Occupied, int Empty, IReadOnlyList<RoomOccupancy> Rooms);

/// <summary>A room, or one bed in a room that is let by bed.</summary>
/// <param name="LastDay">When it becomes free, if notice was given.</param>
public sealed record RoomOccupancy(
    Guid UnitId,
    Guid? UnitSpaceId,
    string Name,
    OperationalStatus OperationalStatus,
    bool IsOccupied,
    Guid? LeaseId,
    string? LeaseNumber,
    IReadOnlyList<string> Tenants,
    DateOnly? LastDay);
