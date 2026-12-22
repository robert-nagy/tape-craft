using Microsoft.EntityFrameworkCore;
using TapeCraft.Domain;

namespace TapeCraft.Api.Infrastructure.Persistence;

public sealed class EfLibrarySyncStore(TapeCraftDbContext db) : ILibrarySyncStore
{
    public async Task<SyncStatus?> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var sync = await db.LibrarySyncs.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == userId, cancellationToken);
        return sync is null ? null : Status(sync);
    }

    private static SyncStatus Status(LibrarySync sync) => new(sync.Phase, sync.NextOffset, sync.Total, sync.Revision);

    public async Task<SyncStatus?> CommitAsync(Guid userId, string action, Guid revision, int offset, int total,
        IReadOnlyList<LibrarySong> songs, ValidatedLibraryPage validated, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var owner = await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {userId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (owner is null) return null;
        var sync = await db.LibrarySyncs.SingleOrDefaultAsync(s => s.UserId == userId, cancellationToken);
        if (revision != (sync?.Revision ?? Guid.Empty)) return null;
        if (action == "start")
        {
            await db.LibrarySyncItems.Where(i => i.UserId == userId).ExecuteDeleteAsync(cancellationToken);
            sync ??= new LibrarySync { UserId = userId };
            if (db.Entry(sync).State == EntityState.Detached) db.LibrarySyncs.Add(sync);
            sync.Phase = "partial";
        }
        else if (sync?.Phase != "partial" || sync.NextOffset != offset) return null;
        if (sync!.Total is { } oldTotal && action == "continue" && oldTotal != total)
        {
            sync.Phase = "restartRequired";
            sync.Revision = Guid.NewGuid();
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }
        var seen = await db.LibrarySyncItems.Where(i => i.UserId == userId)
            .Select(i => i.SpotifyTrackId).ToArrayAsync(cancellationToken);
        if (songs.Any(song => seen.Contains(song.SpotifyTrackId)))
        {
            sync.Phase = "restartRequired";
            sync.Revision = Guid.NewGuid();
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }
        var songIds = songs.Select(s => s.SpotifyTrackId).ToArray();
        var existing = await db.Tracks.Where(t => t.UserId == userId && songIds.Contains(t.SpotifyTrackId))
            .Select(t => t.SpotifyTrackId).ToArrayAsync(cancellationToken);
        foreach (var song in songs) db.LibrarySyncItems.Add(new LibrarySyncItem
        {
            UserId = userId, SpotifyTrackId = song.SpotifyTrackId,
            Name = existing.Contains(song.SpotifyTrackId) ? null : song.Name,
            DurationMs = existing.Contains(song.SpotifyTrackId) ? null : song.DurationMs,
            ArtistNames = existing.Contains(song.SpotifyTrackId) ? null : song.ArtistNames,
            AlbumName = existing.Contains(song.SpotifyTrackId) ? null : song.AlbumName
        });
        sync.NextOffset = validated.NextOffset;
        sync.Total = total;
        sync.Revision = Guid.NewGuid();
        await db.SaveChangesAsync(cancellationToken);
        if (validated.Complete)
        {
            var items = await db.LibrarySyncItems.Where(i => i.UserId == userId).ToListAsync(cancellationToken);
            if (items.Count != total) throw new InvalidOperationException("Saved tracks count changed");
            var ids = items.Select(i => i.SpotifyTrackId).ToArray();
            await db.Tracks.Where(t => t.UserId == userId && !ids.Contains(t.SpotifyTrackId)).ExecuteDeleteAsync(cancellationToken);
            foreach (var item in items.Where(i => i.Name is not null))
                db.Tracks.Add(Track.FromSong(userId, new LibrarySong(item.SpotifyTrackId, item.Name!, item.DurationMs!.Value, item.ArtistNames!, item.AlbumName!)));
            db.LibrarySyncItems.RemoveRange(items);
            sync.Phase = "complete";
            await db.SaveChangesAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return Status(sync);
    }
}
