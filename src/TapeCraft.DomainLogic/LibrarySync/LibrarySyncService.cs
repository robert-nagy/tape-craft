using TapeCraft.Domain;

namespace TapeCraft.DomainLogic.LibrarySync;

/// <summary>Copies a listener's Liked Songs from Spotify, one page for each call.</summary>
public sealed class LibrarySyncService(ILibrarySyncStore store, ILikedSongsReader likedSongs, SyncGate gate)
{
    private static readonly IReadOnlySet<string> NothingRead = new HashSet<string>();

    /// <summary>How far the sync got. Asks Spotify nothing.</summary>
    public async Task<SyncProgress> GetProgressAsync(Guid userId, CancellationToken cancellationToken) =>
        await store.FindAsync(userId, cancellationToken) ?? SyncProgress.NotStarted(userId);

    /// <summary>Reads the next page and saves it.</summary>
    /// <param name="revision">The revision of the progress the listener saw when asking.</param>
    public async Task<SyncOutcome> SyncPageAsync(Guid userId, SyncAction action, Guid revision, CancellationToken cancellationToken)
    {
        using var pass = gate.TryEnter(userId);
        if (pass is null) return new SyncOutcome(SyncResult.Busy);

        var progress = await GetProgressAsync(userId, cancellationToken);
        if (progress.Revision != revision) return new SyncOutcome(SyncResult.OutOfDate);

        var startsOver = action == SyncAction.Start;
        if (startsOver) progress.StartOver();
        else if (progress.Phase != SyncPhase.Partial) return new SyncOutcome(SyncResult.OutOfDate);

        // No transaction is open while Spotify answers. The store checks the revision again when it saves.
        var alreadyRead = startsOver ? NothingRead : await store.ReadTrackIdsAsync(userId, cancellationToken);
        var page = await likedSongs.ReadPageAsync(userId, progress.NextOffset, SyncProgress.PageSize, cancellationToken);

        var (verdict, songs) = progress.Read(page, alreadyRead);
        switch (verdict)
        {
            case PageVerdict.Unusable: return new SyncOutcome(SyncResult.PageUnusable);
            case PageVerdict.TrackUnsupported: return new SyncOutcome(SyncResult.TrackUnsupported);
            case PageVerdict.LibraryTooLarge: return new SyncOutcome(SyncResult.LibraryTooLarge);
        }

        // A changed library is saved too, so that it is still known after a reload.
        var saved = await store.SaveAsync(new SyncStep(progress, revision, startsOver, songs), cancellationToken);
        if (saved == SaveResult.OutOfDate) return new SyncOutcome(SyncResult.OutOfDate);
        if (saved == SaveResult.ListenerGone) return new SyncOutcome(SyncResult.ListenerGone);

        return verdict == PageVerdict.LibraryChanged
            ? new SyncOutcome(SyncResult.LibraryChanged)
            : new SyncOutcome(SyncResult.Saved, progress);
    }
}
