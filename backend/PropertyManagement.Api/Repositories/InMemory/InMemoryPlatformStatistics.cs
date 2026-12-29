using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories.InMemory;

public sealed class InMemoryPlatformStatistics(
    InMemoryTable<Organization> organizations,
    InMemoryTable<Membership> memberships,
    InMemoryTable<Property> properties,
    InMemoryTable<Unit> units) : IPlatformStatisticsRepository
{
    public Task<IReadOnlyList<ClientOverview>> ListClientsAsync(CancellationToken cancellationToken)
    {
        var users = memberships.Where(membership => membership.IsActive).ToLookup(membership => membership.OrganizationId);
        var active = ActiveProperties().ToLookup(property => property.OrganizationId);
        var rooms = CountRoomsByProperty();
        return Task.FromResult<IReadOnlyList<ClientOverview>>(
            [.. organizations.Where(_ => true).Select(client => new ClientOverview(
                client.Id,
                client.Name,
                client.Type,
                client.IsActive,
                users[client.Id].Count(),
                active[client.Id].Count(),
                active[client.Id].Sum(property => rooms.GetValueOrDefault(property.Id))))]);
    }

    public Task<int> CountUsersAsync(CancellationToken cancellationToken)
    {
        var activeClients = organizations.Where(client => client.IsActive).Select(client => client.Id).ToHashSet();
        return Task.FromResult(memberships
            .Where(membership => membership.IsActive && activeClients.Contains(membership.OrganizationId))
            .DistinctBy(membership => membership.UserId)
            .Count());
    }

    public Task<IReadOnlyList<PropertyOverview>?> ListPropertiesAsync(int organizationId, CancellationToken cancellationToken)
    {
        if (organizations.Find(organizationId) is null)
        {
            return Task.FromResult<IReadOnlyList<PropertyOverview>?>(null);
        }

        var rooms = CountRoomsByProperty();
        return Task.FromResult<IReadOnlyList<PropertyOverview>?>(
            [.. ActiveProperties()
                .Where(property => property.OrganizationId == organizationId)
                .Select(property => new PropertyOverview(property.Name, rooms.GetValueOrDefault(property.Id)))]);
    }

    private List<Property> ActiveProperties() => properties.Where(property => property.Status == RecordStatus.Active);

    private Dictionary<Guid, int> CountRoomsByProperty() => units
        .Where(unit => unit.OperationalStatus != OperationalStatus.Retired)
        .CountBy(unit => unit.PropertyId)
        .ToDictionary();
}
