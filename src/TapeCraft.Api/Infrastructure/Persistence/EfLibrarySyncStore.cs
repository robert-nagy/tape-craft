using Microsoft.EntityFrameworkCore;
using TapeCraft.Domain;
using TapeCraft.DomainLogic.LibrarySync;

namespace TapeCraft.Api.Infrastructure.Persistence;

public sealed class EfLibrarySyncStore(TapeCraftDbContext db) : ILibrarySyncStore
{
    public Task<SyncProgress?> FindAsync(Guid userId, CancellationToken cancellationToken) =>
        db.LibrarySyncs.AsNoTracking().SingleOrDefaultAsync(sync => sync.UserId == userId, cancellationToken);

    public async Task<IReadOnlySet<string>> ReadTrackIdsAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.LibrarySyncItems.Where(item => item.UserId == userId)
            .Select(item => item.SpotifyTrackId)
            .ToHashSetAsync(cancellationToken);

    public async Task<SaveResult> SaveAsync(SyncStep step, CancellationToken cancellationToken)
    {
        var userId = step.Progress.UserId;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The listener's row stays locked until the commit, so that steps and a deletion take turns.
        var owner = await db.Users.FromSql($"SELECT * FROM users WHERE id = {userId} FOR UPDATE").SingleOrDefaultAsync(cancellationToken);
        if (owner is null) return SaveResult.ListenerGone;

        var stored = await db.LibrarySyncs.SingleOrDefaultAsync(sync => sync.UserId == userId, cancellationToken);
        if ((stored?.Revision ?? Guid.Empty) != step.ExpectedRevision) return SaveResult.OutOfDate;

        if (step.StartsOver) await ItemsOf(userId).ExecuteDeleteAsync(cancellationToken);

        if (stored is null) db.LibrarySyncs.Add(step.Progress);
        else db.Entry(stored).CurrentValues.SetValues(step.Progress);

        await AddItemsAsync(userId, step.Songs, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        if (step.Progress.Phase == SyncPhase.Complete) await PublishAsync(userId, step.Progress.NextOffset, cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return SaveResult.Saved;
    }

    private IQueryable<LibrarySyncItem> ItemsOf(Guid userId) => db.LibrarySyncItems.Where(item => item.UserId == userId);

    /// <summary>Keeps the details only of songs the library does not have, which <see cref="PublishAsync"/> adds.</summary>
    private async Task AddItemsAsync(Guid userId, IReadOnlyList<PositionedSong> songs, CancellationToken cancellationToken)
    {
        var ids = songs.Select(positioned => positioned.Song.SpotifyTrackId).ToArray();
        var known = await db.Tracks.Where(track => track.UserId == userId && ids.Contains(track.SpotifyTrackId))
            .Select(track => track.SpotifyTrackId)
            .ToHashSetAsync(cancellationToken);

        db.LibrarySyncItems.AddRange(songs.Select(positioned => ToItem(userId, positioned, known.Contains(positioned.Song.SpotifyTrackId))));
    }

    private static LibrarySyncItem ToItem(Guid userId, PositionedSong positioned, bool known)
    {
        var (position, song) = positioned;
        var item = new LibrarySyncItem { UserId = userId, Position = position, SpotifyTrackId = song.SpotifyTrackId };
        if (known) return item;

        item.Name = song.Name;
        item.DurationMs = song.DurationMs;
        item.ArtistNames = song.ArtistNames;
        item.AlbumName = song.AlbumName;

        return item;
    }

    /// <summary>Makes the library match the songs that were read.</summary>
    private async Task PublishAsync(Guid userId, int expected, CancellationToken cancellationToken)
    {
        var items = await ItemsOf(userId).ToListAsync(cancellationToken);
        if (items.Count != expected) throw new InvalidOperationException("The saved songs do not match the sync's progress");

        var ids = items.Select(item => item.SpotifyTrackId).ToArray();
        await db.Tracks.Where(track => track.UserId == userId && !ids.Contains(track.SpotifyTrackId)).ExecuteDeleteAsync(cancellationToken);

        // One statement, because a new like moves every song after it.
        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE tracks SET position = item.position FROM library_sync_items item
            WHERE tracks.user_id = {userId} AND item.user_id = {userId} AND item.spotify_track_id = tracks.spotify_track_id
            """, cancellationToken);

        db.Tracks.AddRange(items.Where(item => item.Name is not null).Select(item => Track.FromSong(userId, new PositionedSong(
            item.Position, new LibrarySong(item.SpotifyTrackId, item.Name!, item.DurationMs!.Value, item.ArtistNames!, item.AlbumName!)))));
        db.LibrarySyncItems.RemoveRange(items);
        await db.SaveChangesAsync(cancellationToken);
    }
}
