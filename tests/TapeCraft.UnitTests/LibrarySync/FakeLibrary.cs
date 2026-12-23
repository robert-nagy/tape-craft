using TapeCraft.Domain;
using TapeCraft.DomainLogic.LibrarySync;

namespace TapeCraft.UnitTests.LibrarySync;

/// <summary>Spotify's Liked Songs and the saved sync in memory, for the one listener a test signs in.</summary>
public sealed class FakeLibrary : ILikedSongsReader, ILibrarySyncStore
{
    private readonly HashSet<string> _read = [];

    /// <summary>The saved progress as (phase, offset, total, revision).</summary>
    public SyncProgress? Saved { get; private set; }

    public List<int> Offsets { get; } = [];

    /// <summary>What Spotify answers at an offset; a library of 120 songs unless a test says otherwise.</summary>
    public Func<int, Task<LikedSongsPage>> Read { get; set; } = offset => Task.FromResult(Songs.Page(120, offset, Math.Min(50, 120 - offset)));

    /// <summary>What saving answers, as when another request or a deletion came first.</summary>
    public SaveResult SaveAnswer { get; set; }

    public Exception? StoreFailure { get; set; }

    public Task<LikedSongsPage> ReadPageAsync(Guid userId, int offset, int limit, CancellationToken cancellationToken)
    {
        Offsets.Add(offset);
        return Read(offset);
    }

    public Task<SyncProgress?> FindAsync(Guid userId, CancellationToken cancellationToken) =>
        StoreFailure is null ? Task.FromResult(Saved) : Task.FromException<SyncProgress?>(StoreFailure);

    public Task<IReadOnlySet<string>> ReadTrackIdsAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlySet<string>>(_read.ToHashSet());

    public Task<SaveResult> SaveAsync(SyncStep step, CancellationToken cancellationToken)
    {
        if (SaveAnswer != SaveResult.Saved) return Task.FromResult(SaveAnswer);

        if (step.StartsOver) _read.Clear();
        _read.UnionWith(step.Songs.Select(song => song.Song.SpotifyTrackId));
        Saved = step.Progress;
        return Task.FromResult(SaveResult.Saved);
    }
}
