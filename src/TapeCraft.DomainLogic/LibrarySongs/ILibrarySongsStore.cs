using TapeCraft.Domain;

namespace TapeCraft.DomainLogic.LibrarySongs;

/// <summary>Reads a listener's saved songs in Spotify's order.</summary>
public interface ILibrarySongsStore
{
    /// <summary>
    /// Reads one page from the source that <paramref name="choose"/> names for the listener's sync phase. The phase,
    /// the songs and their number belong to one moment, even when a sync finishes in between.
    /// </summary>
    Task<LibrarySongsPage> ReadAsync(
        Guid userId, Func<SyncPhase, SongSource> choose, int offset, int limit, CancellationToken cancellationToken);
}

public enum SongSource
{
    /// <summary>The library of the last finished sync.</summary>
    Library,

    /// <summary>The songs an unfinished sync has read.</summary>
    SyncedSoFar,
}

/// <param name="Total">How many songs the source holds.</param>
public sealed record LibrarySongsPage(int Total, IReadOnlyList<LibrarySong> Songs);
