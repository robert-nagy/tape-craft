using System.Data;
using Microsoft.EntityFrameworkCore;
using TapeCraft.Domain;
using TapeCraft.DomainLogic.LibrarySongs;

namespace TapeCraft.Api.Infrastructure.Persistence;

public sealed class EfLibrarySongsStore(TapeCraftDbContext db) : ILibrarySongsStore
{
    public async Task<LibrarySongsPage> ReadAsync(
        Guid userId, Func<SyncPhase, SongSource> choose, int offset, int limit, CancellationToken cancellationToken)
    {
        // Every query of this transaction sees the same moment, so a sync that finishes meanwhile moves no songs away.
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var sync = await db.LibrarySyncs.AsNoTracking().SingleOrDefaultAsync(progress => progress.UserId == userId, cancellationToken);
        var songs = choose(sync?.Phase ?? SyncPhase.Idle) == SongSource.SyncedSoFar ? SyncedSoFar(userId) : Library(userId);

        return new LibrarySongsPage(
            await songs.CountAsync(cancellationToken),
            await songs.Skip(offset).Take(limit).ToArrayAsync(cancellationToken));
    }

    /// <summary>Songs synced before positions were kept have none. PostgreSQL puts them last; the ID keeps them in a fixed order.</summary>
    private IQueryable<LibrarySong> Library(Guid userId) =>
        db.Tracks.Where(track => track.UserId == userId)
            .OrderBy(track => track.Position).ThenBy(track => track.Id)
            .Select(track => new LibrarySong(track.SpotifyTrackId, track.Name, track.DurationMs, track.ArtistNames, track.AlbumName));

    /// <summary>A sync keeps only the ID of a song that the library already has, so the library fills in the rest.</summary>
    private IQueryable<LibrarySong> SyncedSoFar(Guid userId) =>
        from item in db.LibrarySyncItems
        where item.UserId == userId
        join track in db.Tracks on new { item.UserId, item.SpotifyTrackId } equals new { track.UserId, track.SpotifyTrackId } into known
        from track in known.DefaultIfEmpty()
        orderby item.Position
        select new LibrarySong(
            item.SpotifyTrackId, item.Name ?? track!.Name, item.DurationMs ?? track!.DurationMs,
            item.ArtistNames ?? track!.ArtistNames, item.AlbumName ?? track!.AlbumName);
}
