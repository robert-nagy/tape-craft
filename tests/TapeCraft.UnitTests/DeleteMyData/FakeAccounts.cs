using System.Collections.Concurrent;
using TapeCraft.Api.Infrastructure.Persistence;
using TapeCraft.DomainLogic.DeleteMyData;

namespace TapeCraft.UnitTests.DeleteMyData;

/// <summary>
/// The listeners as the app's database would know them: every one exists until deleted.
/// </summary>
public sealed class FakeAccounts : IListenerLookup, IDataDeletionStore
{
    private readonly ConcurrentDictionary<Guid, bool> _gone = new();

    public ConcurrentQueue<(Guid ListenerId, bool Cancellable)> Deletions { get; } = new();

    public Exception? DeletionFailure { get; set; }

    public Exception? LookupFailure { get; set; }

    public int Lookups;

    /// <summary>Removes a listener behind the app's back, as another browser's deletion would.</summary>
    public void Remove(Guid listenerId) => _gone[listenerId] = true;

    public Task<bool> ExistsAsync(Guid listenerId, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Lookups);
        return LookupFailure is null ? Task.FromResult(!_gone.ContainsKey(listenerId)) : Task.FromException<bool>(LookupFailure);
    }

    public Task DeleteAllAsync(Guid listenerId, CancellationToken cancellationToken)
    {
        Deletions.Enqueue((listenerId, cancellationToken.CanBeCanceled));
        if (DeletionFailure is not null) return Task.FromException(DeletionFailure);
        Remove(listenerId);
        return Task.CompletedTask;
    }
}
