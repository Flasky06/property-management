using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories;

// Every repository works only within the current organization. A record that belongs to another
// organization is treated as if it did not exist. Text comparisons ignore case.

public interface IPartyRepository
{
    Task<Party?> FindAsync(Guid partyId, CancellationToken cancellationToken);

    Task<bool> IdentityExistsAsync(string identityKey, Guid exceptPartyId, CancellationToken cancellationToken);

    /// <summary>Whether the person has authority for any company on or after the given day.</summary>
    Task<bool> RepresentsACompanyAsync(Guid personId, DateOnly onOrAfter, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(
        IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken);

    Task<Page<Party>> SearchAsync(PartySearch search, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Adds or updates the party, its roles and its representatives together.</summary>
    Task SaveAsync(Party party, CancellationToken cancellationToken);
}
