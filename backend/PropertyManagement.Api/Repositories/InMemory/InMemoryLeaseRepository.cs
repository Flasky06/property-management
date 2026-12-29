using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Repositories.InMemory;

public sealed class InMemoryLeaseRepository(
    InMemoryTable<Lease> table, IUnitRepository units, ICurrentOrganization organization) : ILeaseRepository
{
    private readonly OrganizationRows<Lease> _leases = new(table, organization);

    public Task<Lease?> FindAsync(Guid leaseId, CancellationToken cancellationToken) => Task.FromResult(_leases.Find(leaseId));

    public Task<Page<Lease>> SearchAsync(LeaseSearch search, PageRequest page, CancellationToken cancellationToken)
    {
        var today = organization.Today;
        return Task.FromResult(_leases.GetPage(
            page,
            lease =>
                (search.IncludeVoided || search.Status == LeaseStatus.Void || lease.Voided is null)
                && (search.PropertyId is null || lease.PropertyId == search.PropertyId)
                && (search.UnitId is null || lease.Covers(search.UnitId.Value))
                && (search.TenantId is null || lease.Names(search.TenantId.Value))
                && (search.Status is null || lease.GetStatus(today) == search.Status),
            found => found.OrderByDescending(lease => lease.StartsOn).ThenByDescending(lease => lease.CreatedAt)));
    }

    public Task<IReadOnlyList<Lease>> ListSignedAsync(Guid? propertyId, DateRange days, CancellationToken cancellationToken) =>
        ListSignedAsync(lease => (propertyId is null || lease.PropertyId == propertyId) && lease.GetDays().Overlaps(days));

    public Task<IReadOnlyList<Lease>> ListSignedForUnitAsync(Guid unitId, CancellationToken cancellationToken) =>
        ListSignedAsync(lease => lease.Covers(unitId));

    public Task<IReadOnlyList<Lease>> ListSignedForPartyAsync(Guid partyId, CancellationToken cancellationToken) =>
        ListSignedAsync(lease => lease.Names(partyId));

    public Task SaveAsync(Lease lease, CancellationToken cancellationToken) => _leases.SaveAsync(lease);

    public Task<Lease?> SaveUnlessTakenAsync(Lease lease, CancellationToken cancellationToken) =>
        _leases.SaveUnlessAsync(lease, lease.ClashesWith);

    public Task<bool> PartyHasOpenLeaseAsync(Guid partyId, PartyRole? role, CancellationToken cancellationToken) =>
        Task.FromResult(role is null or PartyRole.Tenant && AnyOpen(lease => lease.NamesFrom(organization.Today, partyId)));

    public Task<bool> PropertyHasOpenLeaseAsync(Guid propertyId, CancellationToken cancellationToken) =>
        Task.FromResult(AnyOpen(lease => lease.PropertyId == propertyId));

    public Task<bool> UnitHasOpenLeaseAsync(Guid unitId, CancellationToken cancellationToken) =>
        Task.FromResult(AnyOpen(lease => lease.Covers(unitId)));

    public async Task<bool> SpaceHasOpenLeaseAsync(Guid unitSpaceId, CancellationToken cancellationToken)
    {
        foreach (var let in _leases.Where(lease => lease.IsOpenOn(organization.Today)).SelectMany(lease => lease.Units))
        {
            if (let.UnitSpaceId == unitSpaceId
                || (let.UnitSpaceId is null
                    && (await units.FindAsync(let.UnitId, cancellationToken))!.Spaces.Exists(space => space.Id == unitSpaceId)))
            {
                return true;
            }
        }

        return false;
    }

    private Task<IReadOnlyList<Lease>> ListSignedAsync(Func<Lease, bool> matches) =>
        Task.FromResult<IReadOnlyList<Lease>>(_leases.Where(lease => lease.HoldsRooms && matches(lease)));

    private bool AnyOpen(Func<Lease, bool> matches)
    {
        var today = organization.Today;
        return _leases.Where(lease => lease.IsOpenOn(today) && matches(lease)).Count > 0;
    }
}
