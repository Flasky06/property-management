using PropertyManagement.Models;

namespace PropertyManagement.Repositories;

/// <summary>
/// The only way to look across clients. It returns names of properties and counts, and nothing about tenants,
/// prices or documents.
/// </summary>
public interface IPlatformStatisticsRepository
{
    Task<IReadOnlyList<ClientOverview>> ListClientsAsync(CancellationToken cancellationToken);

    /// <summary>People who can work for at least one client, each counted once.</summary>
    Task<int> CountUsersAsync(CancellationToken cancellationToken);

    /// <summary>Returns null if there is no such client.</summary>
    Task<IReadOnlyList<PropertyOverview>?> ListPropertiesAsync(int organizationId, CancellationToken cancellationToken);
}
