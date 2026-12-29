using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories;

/// <summary>An open lease is one that is signed and has not ended, including one that starts in the future.</summary>
public interface ILeaseRepository
{
    Task<Lease?> FindAsync(Guid leaseId, CancellationToken cancellationToken);

    /// <summary>Latest start first.</summary>
    Task<Page<Lease>> SearchAsync(LeaseSearch search, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Signed leases that cover any of these days.</summary>
    /// <param name="propertyId">Null for every property.</param>
    Task<IReadOnlyList<Lease>> ListSignedAsync(Guid? propertyId, DateRange days, CancellationToken cancellationToken);

    Task<IReadOnlyList<Lease>> ListSignedForUnitAsync(Guid unitId, CancellationToken cancellationToken);

    /// <summary>Leases that name someone as a tenant at any time.</summary>
    Task<IReadOnlyList<Lease>> ListSignedForPartyAsync(Guid partyId, CancellationToken cancellationToken);

    Task SaveAsync(Lease lease, CancellationToken cancellationToken);

    /// <summary>
    /// Saves a signed lease, with the next number if it has none, unless one of its rooms is already let on any of its
    /// days. The check and the save are one step, so two people cannot let a room at the same moment.
    /// </summary>
    /// <returns>The lease in the way, or null if this one was saved.</returns>
    Task<Lease?> SaveUnlessTakenAsync(Lease lease, CancellationToken cancellationToken);

    /// <param name="role">Limits the check to one role, or null for any part in a lease.</param>
    Task<bool> PartyHasOpenLeaseAsync(Guid partyId, PartyRole? role, CancellationToken cancellationToken);

    Task<bool> PropertyHasOpenLeaseAsync(Guid propertyId, CancellationToken cancellationToken);

    /// <summary>Whether the unit, or any space in it, has an open lease.</summary>
    Task<bool> UnitHasOpenLeaseAsync(Guid unitId, CancellationToken cancellationToken);

    /// <summary>Whether the space itself, or the whole unit around it, has an open lease.</summary>
    Task<bool> SpaceHasOpenLeaseAsync(Guid unitSpaceId, CancellationToken cancellationToken);
}
