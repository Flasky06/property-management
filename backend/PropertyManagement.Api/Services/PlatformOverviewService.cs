using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>Shows the Super Admin how much the platform is used, without opening any client's records.</summary>
public interface IPlatformOverviewService
{
    Task<PlatformOverview> GetAsync(CancellationToken cancellationToken);

    /// <summary>One client's properties and the number of rooms in each.</summary>
    Task<Result<IReadOnlyList<PropertyOverview>>> ListPropertiesAsync(int organizationId, CancellationToken cancellationToken);
}

public sealed class PlatformOverviewService(IPlatformStatisticsRepository statistics) : IPlatformOverviewService
{
    public async Task<PlatformOverview> GetAsync(CancellationToken cancellationToken)
    {
        var clients = await statistics.ListClientsAsync(cancellationToken);
        return new PlatformOverview(
            clients.Count,
            clients.Count(client => client.IsActive),
            await statistics.CountUsersAsync(cancellationToken),
            clients.Sum(client => client.Properties),
            clients.Sum(client => client.Rooms),
            [.. clients.OrderBy(client => client.Name)]);
    }

    public async Task<Result<IReadOnlyList<PropertyOverview>>> ListPropertiesAsync(int organizationId, CancellationToken cancellationToken) =>
        await statistics.ListPropertiesAsync(organizationId, cancellationToken) is { } properties
            ? properties.OrderBy(property => property.Name).ToList()
            : Error.NotFound("organization.not_found", "This organization was not found.");
}
