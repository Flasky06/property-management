using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>Shows who did what and when.</summary>
public interface ITrailService
{
    /// <summary>The current organization's trail.</summary>
    Task<Page<TrailEntryResponse>> SearchAsync(TrailSearch search, PageRequest page, CancellationToken cancellationToken);

    /// <summary>What was done to run the platform, such as onboarding and invoicing clients. Has nothing from inside a client.</summary>
    Task<Page<TrailEntryResponse>> SearchPlatformAsync(TrailSearch search, PageRequest page, CancellationToken cancellationToken);
}

public sealed class TrailService(ITrailRepository trail, IUserRepository users, ICurrentOrganization organization) : ITrailService
{
    public Task<Page<TrailEntryResponse>> SearchAsync(TrailSearch search, PageRequest page, CancellationToken cancellationToken) =>
        ReadAsync(organization.Id, search, page, cancellationToken);

    public Task<Page<TrailEntryResponse>> SearchPlatformAsync(TrailSearch search, PageRequest page, CancellationToken cancellationToken) =>
        ReadAsync(organizationId: null, search, page, cancellationToken);

    private async Task<Page<TrailEntryResponse>> ReadAsync(
        int? organizationId, TrailSearch search, PageRequest page, CancellationToken cancellationToken)
    {
        var found = await trail.SearchAsync(organizationId, search, page, cancellationToken);

        // A membership has no name of its own, so it shows the person's.
        var people = found.Items.Where(entry => entry.RecordType == nameof(Membership)).Select(entry => Guid.Parse(entry.RecordId))
            .Concat(found.Items.Select(entry => entry.UserId).OfType<Guid>())
            .Distinct();
        Dictionary<string, string> names = [];
        foreach (var id in people)
        {
            if (await users.FindAsync(id, cancellationToken) is { } user)
            {
                names[id.ToString()] = user.FullName;
            }
        }

        return found.Map(entry => new TrailEntryResponse(
            entry.Id,
            entry.At,
            entry.UserId,
            entry.UserId is { } userId ? names.GetValueOrDefault(userId.ToString()) : null,
            entry.Action,
            entry.RecordType,
            entry.RecordId,
            entry.RecordName ?? names.GetValueOrDefault(entry.RecordId),
            [.. entry.Changes.Select(change => new TrailChangeResponse(change.Field, change.Before, change.After))]));
    }
}
