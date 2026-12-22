using System.Collections.Concurrent;

namespace TapeCraft.DomainLogic.LibrarySync;

/// <summary>Lets one request at a time sync a listener's library. Shared by all requests of the one app instance.</summary>
public sealed class SyncGate
{
    private readonly ConcurrentDictionary<Guid, bool> _syncing = new();

    /// <summary>Takes the listener's place without waiting. Dispose the pass to give it back; null means it is taken.</summary>
    public IDisposable? TryEnter(Guid userId) => _syncing.TryAdd(userId, true) ? new Pass(this, userId) : null;

    private sealed class Pass(SyncGate gate, Guid userId) : IDisposable
    {
        public void Dispose() => gate._syncing.TryRemove(userId, out _);
    }
}
