namespace TapeCraft.Domain;

public enum SyncPhase
{
    /// <summary>No page has been saved yet.</summary>
    Idle,

    /// <summary>Some pages are saved; the next one can be read.</summary>
    Partial,

    /// <summary>The library changed while it was read, so the saved pages cannot be continued.</summary>
    RestartRequired,

    /// <summary>The whole library is saved.</summary>
    Complete,
}

/// <summary>What a page read from Spotify means for the sync.</summary>
public enum PageVerdict
{
    /// <summary>The page follows the saved ones.</summary>
    Accepted,

    /// <summary>The library changed since the earlier pages were read.</summary>
    LibraryChanged,

    /// <summary>The page is incomplete or contradicts itself.</summary>
    Unusable,
}

/// <param name="Songs">The songs to save; empty unless the page was accepted.</param>
public sealed record PageResult(PageVerdict Verdict, IReadOnlyList<LibrarySong> Songs);

/// <summary>How far a listener's Liked Songs have been read, and the rules for reading the next page.</summary>
public sealed class SyncProgress
{
    /// <summary>The most songs Spotify returns at once.</summary>
    public const int PageSize = 50;

    /// <summary>The largest library TapeCraft keeps.</summary>
    public const int MaxSongs = 10_000;

    public Guid UserId { get; private set; }

    public SyncPhase Phase { get; private set; }

    /// <summary>Changes with every saved step, so that a request made from older progress is recognised.</summary>
    public Guid Revision { get; private set; }

    /// <summary>How many songs are saved, which is also where the next page starts.</summary>
    public int NextOffset { get; private set; }

    /// <summary>How many songs the library holds; null until the first page is read.</summary>
    public int? Total { get; private set; }

    public static SyncProgress NotStarted(Guid userId) => new() { UserId = userId };

    /// <summary>Reads the library again from its first song.</summary>
    public void StartOver()
    {
        Phase = SyncPhase.Partial;
        NextOffset = 0;
        Total = null;
    }

    /// <summary>
    /// Decides what <paramref name="page"/>, read at <see cref="NextOffset"/>, means, and moves on accordingly.
    /// An unusable page changes nothing.
    /// </summary>
    /// <param name="alreadyRead">The track IDs of the pages saved so far.</param>
    public PageResult Read(LikedSongsPage page, IReadOnlySet<string> alreadyRead)
    {
        if (page is not { Total: { } total, Entries: { } entries } || total is < 0 or > MaxSongs) return Rejected(PageVerdict.Unusable);
        if (NextOffset > total || entries.Count != Math.Min(PageSize, total - NextOffset)) return Rejected(PageVerdict.Unusable);

        var songs = entries.Select(ToSong).OfType<LibrarySong>().ToArray();
        if (songs.Length != entries.Count) return Rejected(PageVerdict.Unusable);
        if (songs.DistinctBy(song => song.SpotifyTrackId).Count() != songs.Length) return Rejected(PageVerdict.Unusable);

        if (Total is { } known && known != total) return Changed();
        if (songs.Any(song => alreadyRead.Contains(song.SpotifyTrackId))) return Changed();

        Total = total;
        NextOffset += songs.Length;
        Phase = NextOffset == total ? SyncPhase.Complete : SyncPhase.Partial;
        Revision = Guid.NewGuid();

        return new PageResult(PageVerdict.Accepted, songs);
    }

    private PageResult Changed()
    {
        Phase = SyncPhase.RestartRequired;
        Revision = Guid.NewGuid();

        return Rejected(PageVerdict.LibraryChanged);
    }

    private static PageResult Rejected(PageVerdict verdict) => new(verdict, []);

    /// <summary>The song, or null when a detail is missing.</summary>
    private static LibrarySong? ToSong(LikedSongEntry? entry)
    {
        if (string.IsNullOrWhiteSpace(entry?.SpotifyTrackId) || string.IsNullOrWhiteSpace(entry.Name)) return null;
        if (entry.DurationMs is not { } duration || duration < 0 || string.IsNullOrWhiteSpace(entry.AlbumName)) return null;
        if (entry.ArtistNames is not { Count: > 0 } artists || artists.Any(string.IsNullOrWhiteSpace)) return null;

        return new LibrarySong(entry.SpotifyTrackId, entry.Name, duration, artists.Select(name => name!).ToArray(), entry.AlbumName);
    }
}
