using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>Works out from the leases which rooms are let, so it can never disagree with them.</summary>
public interface IOccupancyService
{
    /// <param name="onDay">Today, if empty.</param>
    Task<Result<OccupancyResponse>> GetAsync(Guid propertyId, DateOnly? onDay, CancellationToken cancellationToken);
}

public sealed class OccupancyService(
    IPropertyRepository properties,
    IUnitRepository units,
    ILeaseRepository leases,
    ICurrentOrganization organization) : IOccupancyService
{
    public async Task<Result<OccupancyResponse>> GetAsync(Guid propertyId, DateOnly? onDay, CancellationToken cancellationToken)
    {
        if (await properties.FindAsync(propertyId, cancellationToken) is null)
        {
            return PropertyService.NotFound;
        }

        var day = onDay ?? organization.Today;
        var signed = await leases.ListSignedAsync(propertyId, new DateRange(day, day), cancellationToken);
        List<RoomOccupancy> rooms = [];
        foreach (var unit in await units.ListInUseAsync(propertyId, cancellationToken))
        {
            if (unit.LettingMode == LettingMode.WholeUnit)
            {
                rooms.Add(Describe(unit, space: null));
                continue;
            }

            rooms.AddRange(unit.Spaces
                .Where(space => space.OperationalStatus != OperationalStatus.Retired)
                .OrderBy(space => space.Label, StringComparer.OrdinalIgnoreCase)
                .Select(space => Describe(unit, space)));
        }

        var occupied = rooms.Count(room => room.IsOccupied);
        return new OccupancyResponse(day, occupied, rooms.Count - occupied, rooms);

        RoomOccupancy Describe(Unit unit, UnitSpace? space)
        {
            var lease = signed.FirstOrDefault(lease => lease.Units.Exists(let =>
                let.UnitId == unit.Id && (let.UnitSpaceId is null || let.UnitSpaceId == space?.Id)));
            return new RoomOccupancy(
                unit.Id,
                space?.Id,
                space is null ? unit.UnitNumber : $"{unit.UnitNumber} / {space.Label}",
                unit.OperationalStatus == OperationalStatus.Available && space is not null ? space.OperationalStatus : unit.OperationalStatus,
                lease is not null,
                lease?.Id,
                lease?.Reference,
                [.. lease?.GetTermsOn(day).Tenants.Select(tenant => tenant.Name) ?? []],
                lease?.LastDay);
        }
    }
}
