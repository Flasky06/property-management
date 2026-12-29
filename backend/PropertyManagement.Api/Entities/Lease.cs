namespace PropertyManagement.Entities;

/// <summary>
/// An agreement to rent one or more rooms or beds. Its terms are fixed once it is signed. A change adds a new version
/// and keeps the old one.
/// </summary>
public sealed class Lease : OrganizationEntity, INumbered, IVoidable
{
    /// <summary>Given at signing, so a draft that is voided leaves no gap in the numbers.</summary>
    public int? Number { get; set; }

    public Guid PropertyId { get; set; }

    public List<LeasedUnit> Units { get; set; } = [];

    public DateOnly StartsOn { get; set; }

    public string CurrencyCode { get; set; } = "";

    /// <summary>Oldest first. A draft has one.</summary>
    public List<LeaseTerms> Terms { get; set; } = [];

    /// <summary>The date on the signed paper. A scan of it can be uploaded as a document.</summary>
    public DateOnly? SignedOn { get; set; }

    /// <summary>
    /// Set when the tenant leaves or gives notice. Until then the room stays let, even after the agreed end date,
    /// because the tenant may still be in it.
    /// </summary>
    public DateOnly? LastDay { get; set; }

    public string? EndReason { get; set; }

    public required DateTimeOffset CreatedAt { get; init; }

    public Voided? Voided { get; set; }

    public string? Reference => Number is null ? null : $"LSE-{Number:00000}";

    /// <summary>Drafts and void leases do not hold a room.</summary>
    public bool HoldsRooms => SignedOn is not null && Voided is null;

    public DateRange GetDays() => new(StartsOn, LastDay);

    public bool IsOpenOn(DateOnly day) => HoldsRooms && !(LastDay < day);

    public LeaseStatus GetStatus(DateOnly today) =>
        Voided is not null ? LeaseStatus.Void
        : SignedOn is null ? LeaseStatus.Draft
        : LastDay < today ? LeaseStatus.Ended
        : StartsOn > today ? LeaseStatus.Upcoming
        : LeaseStatus.Active;

    public LeaseTerms GetLatestTerms() => Terms.FindLast(terms => terms.Voided is null)!;

    /// <summary>
    /// The version that applied on a day, or the nearest one for a day outside the lease. A change that would have started
    /// after the tenant left never applied.
    /// </summary>
    public LeaseTerms GetTermsOn(DateOnly day)
    {
        var applied = GetDays().Nearest(day);
        return Terms.FindLast(terms => terms.Voided is null && terms.EffectiveFrom <= applied) ?? Terms[0];
    }

    public bool Covers(Guid unitId) => Units.Exists(unit => unit.UnitId == unitId);

    /// <summary>Whether someone was, is or will be a tenant.</summary>
    public bool Names(Guid partyId) =>
        Terms.Exists(terms => terms.Voided is null && terms.Tenants.Exists(tenant => tenant.PartyId == partyId));

    /// <summary>Whether someone is named now or in a change that is still to come.</summary>
    public bool NamesFrom(DateOnly day, Guid partyId)
    {
        var current = GetTermsOn(day);
        return Terms.Exists(terms =>
            terms.Voided is null && terms.Version >= current.Version && terms.Tenants.Exists(tenant => tenant.PartyId == partyId));
    }

    /// <summary>A room let as a whole clashes with every bed in it. Two different beds do not clash.</summary>
    public bool ClashesWith(Lease other) =>
        HoldsRooms && other.HoldsRooms && Id != other.Id && GetDays().Overlaps(other.GetDays())
        && Units.Exists(unit => other.Units.Exists(taken =>
            taken.UnitId == unit.UnitId && (taken.UnitSpaceId is null || unit.UnitSpaceId is null || taken.UnitSpaceId == unit.UnitSpaceId)));
}

/// <param name="Name">The client's own name for the room, with the bed if it is let by bed. A copy.</param>
public sealed record LeasedUnit(Guid UnitId, Guid? UnitSpaceId, string Name);

/// <summary>One signed version of a lease. Never changed after signing.</summary>
public sealed record LeaseTerms : IVoidable
{
    public required int Version { get; init; }

    public required DateOnly EffectiveFrom { get; init; }

    public DateOnly? SignedOn { get; set; }

    /// <summary>Why the terms changed. Empty for the first version.</summary>
    public string? Reason { get; init; }

    /// <summary>The first one receives the invoices.</summary>
    public List<LeaseTenant> Tenants { get; set; } = [];

    /// <summary>The agreed end. Empty if it runs until someone gives notice.</summary>
    public DateOnly? EndsOn { get; init; }

    /// <summary>The day of the month that payment is due.</summary>
    public required int DueDay { get; init; }

    public List<LeaseCharge> Charges { get; init; } = [];

    /// <summary>
    /// Whether a month that is only partly rented costs the same as a full one. Otherwise the tenant pays for the days.
    /// </summary>
    public bool ChargePartMonthsInFull { get; init; }

    public LatePenalty? LatePenalty { get; init; }

    public RentIncrease? RentIncrease { get; init; }

    public string? Notes { get; init; }

    public Voided? Voided { get; set; }

    public LeaseCharge GetRent() => Charges.Find(charge => charge.Category == ChargeCategory.BaseRent)!;
}

/// <param name="Name">A copy, so the lease still shows who signed it if their name changes.</param>
public sealed record LeaseTenant(Guid PartyId, string Name);

/// <param name="Amount">For each payment, or for each unit used if the charge follows a meter.</param>
/// <param name="EveryMonths">1 is monthly, 3 is quarterly. Empty if it is paid once or follows a meter.</param>
/// <param name="UnitOfMeasure">Set only if the charge follows a meter.</param>
public sealed record LeaseCharge(
    Guid ChargeTypeId, string Name, ChargeCategory Category, BillingTiming BillingTiming, decimal Amount, int? EveryMonths, string? UnitOfMeasure);

/// <param name="Value">A percentage of what is overdue, or an amount.</param>
/// <param name="GraceDays">Days after the due day before it applies.</param>
public sealed record LatePenalty(AdjustmentKind Kind, decimal Value, int GraceDays);

/// <param name="EveryMonths">Empty if it happens once.</param>
public sealed record RentIncrease(AdjustmentKind Kind, decimal Value, DateOnly NextOn, int? EveryMonths)
{
    /// <summary>Works from the current rent, so yearly percentages add up on each other.</summary>
    public decimal ApplyTo(decimal rent) => Kind == AdjustmentKind.Percentage
        ? Money.Round(rent * (1 + (Value / 100)))
        : rent + Value;
}
