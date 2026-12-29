using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories;

/// <summary>Entries can be added and read. There is no way to change one.</summary>
public interface ITrailRepository
{
    Task AddAsync(TrailEntry entry);

    /// <summary>Newest first.</summary>
    /// <param name="organizationId">Empty for the platform's own trail.</param>
    Task<Page<TrailEntry>> SearchAsync(int? organizationId, TrailSearch search, PageRequest page, CancellationToken cancellationToken);
}
