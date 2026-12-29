using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>Shows what tenants were charged, what they paid and what they owe. Nothing here changes anything.</summary>
public interface IRentAccountService
{
    Task<Result<RentAccountResponse>> GetForLeaseAsync(Guid leaseId, CancellationToken cancellationToken);

    /// <summary>Who was in a room each month and how they paid, newest first. Empty months are included.</summary>
    Task<Result<IReadOnlyList<RentMonth>>> GetForUnitAsync(Guid unitId, CancellationToken cancellationToken);

    /// <summary>Every room a tenant has had and how they paid, newest first.</summary>
    Task<Result<IReadOnlyList<RentMonth>>> GetForTenantAsync(Guid partyId, CancellationToken cancellationToken);

    /// <summary>Leases with something overdue, including those that have ended.</summary>
    /// <param name="propertyId">Null for every property.</param>
    Task<Result<ArrearsResponse>> FindArrearsAsync(Guid? propertyId, PageRequest page, CancellationToken cancellationToken);
}

public sealed class RentAccountService(
    ILeaseRepository leases,
    IUnitRepository units,
    IPartyRepository parties,
    IPropertyRepository properties,
    LeaseAccountReader accounts,
    ICurrentOrganization organization) : IRentAccountService
{
    /// <summary>Keeps a very old lease from filling the answer with empty months.</summary>
    private const int MonthsShown = 120;

    public async Task<Result<RentAccountResponse>> GetForLeaseAsync(Guid leaseId, CancellationToken cancellationToken)
    {
        var found = await leases.FindSignedAsync(leaseId, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        var (lease, today) = (found.Value, organization.Today);
        var account = await accounts.ReadAsync(leaseId, cancellationToken);
        return new RentAccountResponse(
            leaseId,
            lease.Reference!,
            lease.GetStatus(today),
            [.. lease.Units.Select(unit => unit.Name)],
            [.. lease.GetTermsOn(today).Tenants.Select(tenant => tenant.Name)],
            lease.CurrencyCode,
            account.Charged,
            account.Paid,
            account.WrittenOff,
            account.Owed,
            account.FindOverdue(today).Sum(charge => charge.Left),
            account.Overpaid,
            NewestFirst(GetMonths(lease, account)));
    }

    public async Task<Result<IReadOnlyList<RentMonth>>> GetForUnitAsync(Guid unitId, CancellationToken cancellationToken)
    {
        if (await units.FindAsync(unitId, cancellationToken) is not { } unit)
        {
            return UnitService.NotFound;
        }

        var months = await GetMonthsAsync(await leases.ListSignedForUnitAsync(unitId, cancellationToken), cancellationToken);
        var let = months.Select(month => month.Month).ToHashSet();
        var thisMonth = Months.StartOf(organization.Today);
        for (var month = let.Append(thisMonth).Min(); month <= thisMonth; month = month.AddMonths(1))
        {
            if (!let.Contains(month))
            {
                months.Add(RentMonth.Vacant(month, unit.UnitNumber));
            }
        }

        return NewestFirst(months);
    }

    public async Task<Result<IReadOnlyList<RentMonth>>> GetForTenantAsync(Guid partyId, CancellationToken cancellationToken) =>
        await parties.FindAsync(partyId, cancellationToken) is null
            ? PartyService.NotFound
            : NewestFirst(await GetMonthsAsync(await leases.ListSignedForPartyAsync(partyId, cancellationToken), cancellationToken));

    public async Task<Result<ArrearsResponse>> FindArrearsAsync(Guid? propertyId, PageRequest page, CancellationToken cancellationToken)
    {
        if (propertyId is not null && await properties.FindAsync(propertyId.Value, cancellationToken) is null)
        {
            return PropertyService.NotFound;
        }

        var today = organization.Today;
        var byLease = await accounts.ReadInvoicedAsync(propertyId, cancellationToken);
        var late = (await leases.ListSignedAsync(propertyId, new DateRange(DateOnly.MinValue, today), cancellationToken))
            .Where(lease => byLease.ContainsKey(lease.Id))
            .Select(lease => LeaseArrears.From(lease, byLease[lease.Id], today))
            .OfType<LeaseArrears>()
            .OrderBy(lease => lease.OldestDueOn)
            .ThenByDescending(lease => lease.Arrears)
            .ToList();
        return new ArrearsResponse(
            today,
            [.. late.GroupBy(lease => lease.CurrencyCode).Select(group => new ArrearsTotal(group.Key, group.Sum(lease => lease.Arrears), group.Count()))],
            late.TakePage(page, late.Count));
    }

    private async Task<List<RentMonth>> GetMonthsAsync(IReadOnlyList<Lease> found, CancellationToken cancellationToken)
    {
        var byLease = await accounts.ReadAsync(found.Select(lease => lease.Id), cancellationToken);
        return [.. found.SelectMany(lease => GetMonths(lease, byLease[lease.Id]))];
    }

    /// <summary>From the start of a lease to today, or later if a coming month was already invoiced.</summary>
    private IEnumerable<RentMonth> GetMonths(Lease lease, LeaseAccount account)
    {
        var today = organization.Today;
        var last = Months.StartOf(lease.GetDays().Nearest(account.Charges.Select(charge => charge.Month).Append(today).Max()));
        var first = Months.StartOf(lease.StartsOn);
        var earliest = last.AddMonths(1 - MonthsShown);
        for (var month = first > earliest ? first : earliest; month <= last; month = month.AddMonths(1))
        {
            yield return RentMonth.From(lease, account, month, today);
        }
    }

    private static RentMonth[] NewestFirst(IEnumerable<RentMonth> months) =>
        [.. months.OrderByDescending(month => month.Month).ThenByDescending(month => month.FirstDay)];
}
