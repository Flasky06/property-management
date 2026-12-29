using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories;

public interface IUnitRepository
{
    Task<Unit?> FindAsync(Guid unitId, CancellationToken cancellationToken);

    /// <summary>Every unit in a property that is not retired, in order of its name.</summary>
    Task<IReadOnlyList<Unit>> ListInUseAsync(Guid propertyId, CancellationToken cancellationToken);

    Task<bool> NumberExistsAsync(Guid propertyId, string unitNumber, Guid exceptUnitId, CancellationToken cancellationToken);

    Task<Page<Unit>> SearchAsync(Guid propertyId, UnitSearch search, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Adds or updates the unit, its spaces and its attributes together.</summary>
    Task SaveAsync(Unit unit, CancellationToken cancellationToken);
}
