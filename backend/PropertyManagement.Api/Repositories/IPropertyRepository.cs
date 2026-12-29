using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories;

public interface IPropertyRepository
{
    Task<Property?> FindAsync(Guid propertyId, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, Guid exceptPropertyId, CancellationToken cancellationToken);

    /// <summary>Whether the party owns any property that is not archived.</summary>
    Task<bool> IsActiveOwnerAsync(Guid partyId, CancellationToken cancellationToken);

    Task<Page<Property>> SearchAsync(PropertySearch search, PageRequest page, CancellationToken cancellationToken);

    Task SaveAsync(Property property, CancellationToken cancellationToken);
}
