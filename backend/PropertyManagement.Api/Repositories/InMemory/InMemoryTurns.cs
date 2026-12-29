using System.Collections.Concurrent;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories.InMemory;

public sealed class InMemoryTurns : ITurns
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _queues = new();

    public async Task<IDisposable> WaitAsync(string about, CancellationToken cancellationToken)
    {
        var queue = _queues.GetOrAdd(about, _ => new SemaphoreSlim(1));
        return await queue.WaitAsync(LongestWait, cancellationToken) ? new Turn(queue) : throw new BusyException();
    }

    private sealed class Turn(SemaphoreSlim queue) : IDisposable
    {
        public void Dispose() => queue.Release();
    }
}
