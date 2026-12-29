using PropertyManagement.Entities;

namespace PropertyManagement.Repositories;

public interface IListPriceRepository
{
    Task<ListPrice?> FindAsync(Guid listPriceId, CancellationToken cancellationToken);

    /// <summary>Includes voided prices.</summary>
    Task<IReadOnlyList<ListPrice>> ListForCategoryAsync(Guid unitCategoryId, CancellationToken cancellationToken);

    /// <summary>Only the unit's own prices, not its category's. Includes voided prices.</summary>
    Task<IReadOnlyList<ListPrice>> ListForUnitAsync(Guid unitId, CancellationToken cancellationToken);

    /// <summary>Whether this charge has any price that is not void, for any unit or category.</summary>
    Task<bool> ExistForChargeAsync(Guid chargeTypeId, CancellationToken cancellationToken);

    Task SaveAsync(ListPrice price, CancellationToken cancellationToken);
}
