using PropertyManagement.Entities;

namespace PropertyManagement.Repositories;

public interface IChargeTypeRepository
{
    Task<ChargeType?> FindAsync(Guid chargeTypeId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ChargeType>> ListAsync(CancellationToken cancellationToken);

    Task SaveAsync(ChargeType chargeType, CancellationToken cancellationToken);
}
