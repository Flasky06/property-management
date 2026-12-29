using PropertyManagement.Entities;

namespace PropertyManagement.Repositories;

public interface IAttributeDefinitionRepository
{
    Task<AttributeDefinition?> FindAsync(Guid attributeDefinitionId, CancellationToken cancellationToken);

    Task<IReadOnlyList<AttributeDefinition>> ListAsync(CancellationToken cancellationToken);

    Task SaveAsync(AttributeDefinition definition, CancellationToken cancellationToken);
}
