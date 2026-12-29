using PropertyManagement.Entities;

namespace PropertyManagement.Services;

/// <summary>
/// Works out what a signed lease says is due in a month. It reads nothing but the lease, so the same lease always gives
/// the same answer. Meter readings are added by the invoice. Deposits are left out: they are not rent.
/// </summary>
public static class RentCalculator
{
    /// <param name="month">Its first day.</param>
    public static LeaseBill GetBill(Lease lease, DateOnly month)
    {
        var versions = FindVersions(lease);
        List<InvoiceLine> lines = [];
        foreach (var charge in versions
            .SelectMany(version => version.Charges)
            .Where(charge => charge.Amount > 0)
            .DistinctBy(charge => charge.ChargeTypeId)
            .OrderBy(charge => charge.Category)
            .ThenBy(charge => charge.Name))
        {
            lines.AddRange(GetPaidOnce(versions, charge.ChargeTypeId, month));
            lines.AddRange(FindRuns(versions, charge.ChargeTypeId).SelectMany(run => GetRepeated(run, month)));
        }

        var terms = lease.GetTermsOn(month);
        return new LeaseBill(Later(new DateOnly(month.Year, month.Month, terms.DueDay), lease.StartsOn), terms.Tenants, lines);
    }

    private static List<TermsVersion> FindVersions(Lease lease)
    {
        var lastDay = lease.LastDay ?? DateOnly.MaxValue;
        var versions = lease.Terms.FindAll(terms => terms.Voided is null && terms.EffectiveFrom <= lastDay);
        return
        [
            .. versions.Select((terms, index) => new TermsVersion(
                terms.EffectiveFrom, index + 1 < versions.Count ? versions[index + 1].EffectiveFrom.AddDays(-1) : lastDay, terms)),
        ];
    }

    /// <summary>A charge that is paid once is due when it first appears. Repeating it in later terms does not charge it again.</summary>
    private static List<InvoiceLine> GetPaidOnce(List<TermsVersion> versions, Guid chargeTypeId, DateOnly month)
    {
        var first = versions.Find(version => version.Find(chargeTypeId) is { EveryMonths: null, Amount: > 0 });
        if (first is null || Months.StartOf(first.From) != month)
        {
            return [];
        }

        var charge = first.Find(chargeTypeId)!;
        return [new InvoiceLine(chargeTypeId, charge.Name, first.From, first.From, Money.Round(charge.Amount))];
    }

    /// <summary>
    /// Joins terms that follow each other and are paid equally often. A new rent then keeps the same payment months, while
    /// a switch from monthly to quarterly starts counting again.
    /// </summary>
    private static List<List<ChargePart>> FindRuns(List<TermsVersion> versions, Guid chargeTypeId)
    {
        List<List<ChargePart>> runs = [];
        foreach (var version in versions)
        {
            if (version.Find(chargeTypeId) is not { EveryMonths: { } everyMonths } charge)
            {
                continue;
            }

            var part = new ChargePart(version.From, version.To, charge, everyMonths, version.Terms.ChargePartMonthsInFull);
            if (runs.Count > 0 && runs[^1][^1].ContinuesInto(part))
            {
                runs[^1].Add(part);
            }
            else
            {
                runs.Add([part]);
            }
        }

        return runs;
    }

    private static List<InvoiceLine> GetRepeated(List<ChargePart> run, DateOnly month)
    {
        var (first, runEnd) = (run[0], run[^1].To);
        for (var start = Months.StartOf(first.From); start <= month && start <= runEnd; start = start.AddMonths(first.EveryMonths))
        {
            var end = Earlier(Months.EndOf(start.AddMonths(first.EveryMonths - 1)), runEnd);
            var invoicedIn = first.Charge.BillingTiming == BillingTiming.Advance ? start : Months.StartOf(end).AddMonths(1);
            if (invoicedIn == month)
            {
                return GetPeriod(run, start, end);
            }
        }

        return [];
    }

    /// <summary>One line for the whole period, or one for each amount if it changed on the way.</summary>
    private static List<InvoiceLine> GetPeriod(List<ChargePart> run, DateOnly start, DateOnly end)
    {
        List<Piece> pieces = [];
        for (var month = start; month <= end; month = month.AddMonths(1))
        {
            foreach (var piece in SplitMonth(run, month, Earlier(Months.EndOf(month), end)))
            {
                if (pieces.Count > 0 && pieces[^1].Charge == piece.Charge)
                {
                    pieces[^1] = pieces[^1] with { To = piece.To, Amount = pieces[^1].Amount + piece.Amount };
                }
                else
                {
                    pieces.Add(piece);
                }
            }
        }

        return
        [
            .. pieces
                .Where(piece => piece.Amount > 0)
                .Select(piece => new InvoiceLine(
                    piece.Charge.ChargeTypeId, piece.Charge.Name, piece.From, piece.To, Money.Round(piece.Amount / run[0].EveryMonths))),
        ];
    }

    /// <summary>What each part of the run costs in one month, for the days it covers.</summary>
    private static IEnumerable<Piece> SplitMonth(List<ChargePart> run, DateOnly month, DateOnly lastDay)
    {
        foreach (var part in run.Where(part => part.From <= lastDay && part.To >= month))
        {
            var from = Later(part.From, month);
            if (part.IsInFull)
            {
                // The terms at the start of the month set the price of all of it.
                yield return new Piece(from, lastDay, part.Charge, part.Charge.Amount);
                yield break;
            }

            var to = Earlier(part.To, lastDay);
            var days = to.DayNumber - from.DayNumber + 1;
            yield return new Piece(from, to, part.Charge, part.Charge.Amount * days / DateTime.DaysInMonth(month.Year, month.Month));
        }
    }

    private static DateOnly Earlier(DateOnly one, DateOnly other) => one < other ? one : other;

    private static DateOnly Later(DateOnly one, DateOnly other) => one > other ? one : other;

    /// <summary>Terms, with the days they applied.</summary>
    private sealed record TermsVersion(DateOnly From, DateOnly To, LeaseTerms Terms)
    {
        /// <summary>Without those that need a meter reading, and without deposits.</summary>
        public List<LeaseCharge> Charges { get; } =
            Terms.Charges.FindAll(charge => charge is { UnitOfMeasure: null, Category: not ChargeCategory.SecurityDeposit });

        public LeaseCharge? Find(Guid chargeTypeId) => Charges.Find(charge => charge.ChargeTypeId == chargeTypeId);
    }

    /// <summary>One repeated charge, with the days it had this price.</summary>
    private sealed record ChargePart(DateOnly From, DateOnly To, LeaseCharge Charge, int EveryMonths, bool IsInFull)
    {
        public bool ContinuesInto(ChargePart next) =>
            To.AddDays(1) == next.From && EveryMonths == next.EveryMonths && Charge.BillingTiming == next.Charge.BillingTiming;
    }

    /// <summary>What some days cost at one price, before rounding.</summary>
    private sealed record Piece(DateOnly From, DateOnly To, LeaseCharge Charge, decimal Amount);
}

/// <summary>What a lease says is due in one month.</summary>
public sealed record LeaseBill(DateOnly DueOn, IReadOnlyList<LeaseTenant> Tenants, IReadOnlyList<InvoiceLine> Lines)
{
    private IEnumerable<(Guid, DateOnly, decimal)> Amounts => Lines.Select(line => (line.ChargeTypeId, line.From, line.Amount));

    /// <summary>
    /// Whether the same people owe the same amounts on the same day. The days a line covers may differ, because a lease
    /// that charges whole months costs the same whichever day the tenant leaves.
    /// </summary>
    public bool Matches(LeaseBill other) =>
        DueOn == other.DueOn && Tenants.SequenceEqual(other.Tenants) && Amounts.SequenceEqual(other.Amounts);
}
