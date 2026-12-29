using System.Collections.Concurrent;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories.InMemory;

public sealed class InMemorySavedAnswers(TimeProvider clock) : ISavedAnswerRepository
{
    private readonly ConcurrentDictionary<(Guid UserId, string Key), SavedAnswer> _answers = new();

    public Task<SavedAnswer?> FindAsync(Guid userId, string key, CancellationToken cancellationToken) =>
        Task.FromResult(_answers.TryGetValue((userId, key), out var answer) && !IsOld(answer) ? answer : null);

    public Task SaveAsync(Guid userId, string key, SavedAnswer answer, CancellationToken cancellationToken)
    {
        foreach (var old in _answers.Where(saved => IsOld(saved.Value)))
        {
            _answers.TryRemove(old);
        }

        _answers[(userId, key)] = answer;
        return Task.CompletedTask;
    }

    private bool IsOld(SavedAnswer answer) => answer.SavedAt < clock.GetUtcNow().AddDays(-1);
}
