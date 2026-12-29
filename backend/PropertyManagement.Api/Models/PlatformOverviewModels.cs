using PropertyManagement.Entities;

namespace PropertyManagement.Models;

/// <param name="Users">People who can work for at least one client. Someone who works for two is counted once.</param>
public sealed record PlatformOverview(
    int Clients, int ActiveClients, int Users, int Properties, int Rooms, IReadOnlyList<ClientOverview> ClientList);

/// <param name="Users">Leaves out people whose access was turned off.</param>
/// <param name="Properties">Leaves out archived ones.</param>
/// <param name="Rooms">Units of every kind in those properties, except retired ones.</param>
public sealed record ClientOverview(int Id, string Name, OrganizationType Type, bool IsActive, int Users, int Properties, int Rooms);

public sealed record PropertyOverview(string Name, int Rooms);
