using PropertyManagement.Models;

namespace PropertyManagement.Repositories;

/// <summary>With a database, an answer is saved in the same transaction as what it is about, so there is never one without the other.</summary>
public interface ISavedAnswerRepository
{
    /// <param name="key">Chosen by the client. Two users can choose the same one.</param>
    /// <returns>Null if there is none, or it is more than a day old.</returns>
    Task<SavedAnswer?> FindAsync(Guid userId, string key, CancellationToken cancellationToken);

    Task SaveAsync(Guid userId, string key, SavedAnswer answer, CancellationToken cancellationToken);
}
