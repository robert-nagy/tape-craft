using TapeCraft.Domain;
using TapeCraft.DomainLogic.LibrarySongs;

namespace TapeCraft.UnitTests.LibrarySongs;

/// <summary>A saved library of one song and an unfinished sync of two, for whoever asks.</summary>
public sealed class FakeSongs : ILibrarySongsStore
{
    private static readonly LibrarySong Saved = new("saved", "Saved", 61_000, ["Ada", "Bob"], "Album");

    /// <summary>How far the listener's sync got.</summary>
    public SyncPhase Phase { get; set; } = SyncPhase.Complete;

    public List<(Guid UserId, int Offset, int Limit)> Reads { get; } = [];

    public Task<LibrarySongsPage> ReadAsync(
        Guid userId, Func<SyncPhase, SongSource> choose, int offset, int limit, CancellationToken cancellationToken)
    {
        Reads.Add((userId, offset, limit));

        return Task.FromResult(choose(Phase) == SongSource.Library
            ? new LibrarySongsPage(1, [Saved])
            : new LibrarySongsPage(2, [Saved with { SpotifyTrackId = "read" }, Saved]));
    }
}
