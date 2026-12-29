using PropertyManagement.Entities;

namespace PropertyManagement.Repositories;

public interface IUnitKindRepository
{
    Task<UnitKind?> FindAsync(Guid unitKindId, CancellationToken cancellationToken);

    Task<IReadOnlyList<UnitKind>> ListAsync(CancellationToken cancellationToken);

    Task SaveAsync(UnitKind kind, CancellationToken cancellationToken);
}
