using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories;

public interface IWriteOffRepository
{
    Task<WriteOff?> FindAsync(Guid writeOffId, CancellationToken cancellationToken);

    /// <summary>Leaves out voided ones.</summary>
    Task<IReadOnlyList<WriteOff>> ListForLeasesAsync(IReadOnlySet<Guid> leaseIds, CancellationToken cancellationToken);

    /// <summary>Leaves out voided ones.</summary>
    /// <param name="propertyId">Null for every property.</param>
    Task<IReadOnlyList<WriteOff>> ListAsync(Guid? propertyId, CancellationToken cancellationToken);

    /// <summary>Latest first.</summary>
    Task<Page<WriteOff>> SearchAsync(WriteOffSearch search, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Saves a new write-off with the next number. The check and the save are one step.</summary>
    /// <param name="allowSimilar">False refuses one that matches another in lease, amount and day.</param>
    /// <returns>The write-off in the way, or null if this one was saved.</returns>
    Task<WriteOff?> AddUnlessRecordedAsync(WriteOff writeOff, bool allowSimilar, CancellationToken cancellationToken);

    Task SaveAsync(WriteOff writeOff, CancellationToken cancellationToken);
}
