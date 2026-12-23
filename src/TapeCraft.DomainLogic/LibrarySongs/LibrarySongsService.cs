using TapeCraft.Domain;

namespace TapeCraft.DomainLogic.LibrarySongs;

/// <summary>Lists the songs TapeCraft saved for a listener. Asks Spotify nothing.</summary>
public sealed class LibrarySongsService(ILibrarySongsStore store)
{
    public Task<LibrarySongsPage> GetPageAsync(Guid userId, int offset, int limit, CancellationToken cancellationToken) =>
        store.ReadAsync(userId, SourceFor, offset, limit, cancellationToken);

    /// <summary>While a sync is unfinished, the listener watches its songs arrive.</summary>
    private static SongSource SourceFor(SyncPhase phase) =>
        phase is SyncPhase.Partial or SyncPhase.RestartRequired ? SongSource.SyncedSoFar : SongSource.Library;
}
