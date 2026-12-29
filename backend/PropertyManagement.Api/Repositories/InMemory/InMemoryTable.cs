using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Repositories.InMemory;

/// <summary>
/// Keeps a copy of each record, as a database would, so changes that are never saved are lost. Every save goes
/// into the trail.
/// </summary>
public sealed class InMemoryTable<T>(TrailRecorder? trail = null)
    where T : class
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
    };

    private readonly ConcurrentDictionary<object, (Type Type, string Content)> _rows = new();

    public T? Find(object key) => _rows.TryGetValue(key, out var row) ? Read(row) : null;

    public List<T> Where(Func<T, bool> matches) => [.. _rows.Values.Select(Read).Where(matches)];

    /// <exception cref="ChangedMeanwhileException">The record was saved again after this copy of it was read.</exception>
    public Task SaveAsync(object key, T record)
    {
        T? before;
        lock (_rows)
        {
            before = Find(key);
            if (record is IVersioned versioned)
            {
                if (versioned.Version != ((before as IVersioned)?.Version ?? 0))
                {
                    throw new ChangedMeanwhileException();
                }

                versioned.Version++;
            }

            _rows[key] = (record.GetType(), JsonSerializer.Serialize(record, record.GetType(), Json));
        }

        return trail?.RecordSaveAsync(key, before, record) ?? Task.CompletedTask;
    }

    private static T Read((Type Type, string Content) row) => (T)JsonSerializer.Deserialize(row.Content, row.Type, Json)!;
}

/// <summary>The current organization's part of a table. Nothing outside it can be read or changed.</summary>
public sealed class OrganizationRows<T>(InMemoryTable<T> table, ICurrentOrganization organization)
    where T : OrganizationEntity
{
    public T? Find(Guid id) => table.Find(id) is { } record && record.OrganizationId == organization.Id ? record : null;

    public List<T> Where(Func<T, bool> matches)
    {
        var organizationId = organization.Id;
        return table.Where(record => record.OrganizationId == organizationId && matches(record));
    }

    public Page<T> GetPage(PageRequest page, Func<T, bool> matches, Func<T, string> orderBy) =>
        GetPage(page, matches, found => found.OrderBy(orderBy, StringComparer.OrdinalIgnoreCase));

    public Page<T> GetPage(PageRequest page, Func<T, bool> matches, Func<List<T>, IEnumerable<T>> order)
    {
        var found = Where(matches);
        return order(found).TakePage(page, found.Count);
    }

    public Task SaveAsync(T record) => record.OrganizationId == organization.Id
        ? table.SaveAsync(record.Id, record)
        : throw new InvalidOperationException("A record can only be saved by its own organization.");
}

internal static class InMemoryExtensions
{
    private static readonly Lock Saving = new();

    /// <summary>
    /// Saves a record, with the next number if it has none, unless another one is in the way. The check and the save are
    /// one step, as they would be in a database transaction.
    /// </summary>
    /// <returns>The record in the way, or null if this one was saved.</returns>
    public static async Task<T?> SaveUnlessAsync<T>(this OrganizationRows<T> rows, T record, Func<T, bool> isInTheWay)
        where T : OrganizationEntity, INumbered
    {
        Task saving;
        lock (Saving)
        {
            var existing = rows.Where(_ => true);
            if (existing.FirstOrDefault(isInTheWay) is { } other)
            {
                return other;
            }

            record.Number ??= (existing.Max(row => row.Number) ?? 0) + 1;
            saving = rows.SaveAsync(record);
        }

        await saving;
        return null;
    }
}
