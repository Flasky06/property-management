using System.Collections.Concurrent;
using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories.InMemory;

public sealed class InMemoryTrailRepository : ITrailRepository
{
    private readonly ConcurrentQueue<TrailEntry> _entries = new();

    public Task AddAsync(TrailEntry entry)
    {
        _entries.Enqueue(entry);
        return Task.CompletedTask;
    }

    public Task<Page<TrailEntry>> SearchAsync(
        int? organizationId, TrailSearch search, PageRequest page, CancellationToken cancellationToken)
    {
        var found = _entries
            .Where(entry => entry.OrganizationId == organizationId
                && (search.UserId is null || entry.UserId == search.UserId)
                && (search.Action is null || entry.Action == search.Action)
                && (search.RecordId is null || entry.RecordId == search.RecordId)
                && (search.From is null || entry.At >= search.From)
                && (search.To is null || entry.At <= search.To))
            .Reverse()
            .ToList();
        return Task.FromResult(found.TakePage(page, found.Count));
    }
}
