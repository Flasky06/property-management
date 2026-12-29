using PropertyManagement.Entities;

namespace PropertyManagement.Repositories;

public interface IUnitCategoryRepository
{
    Task<UnitCategory?> FindAsync(Guid unitCategoryId, CancellationToken cancellationToken);

    Task<bool> NameExistsAsync(Guid propertyId, string name, Guid exceptCategoryId, CancellationToken cancellationToken);

    Task<IReadOnlyList<UnitCategory>> ListAsync(Guid propertyId, CancellationToken cancellationToken);

    Task SaveAsync(UnitCategory category, CancellationToken cancellationToken);
}
