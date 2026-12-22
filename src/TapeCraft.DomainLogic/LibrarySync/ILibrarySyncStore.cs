using TapeCraft.Domain;

namespace TapeCraft.DomainLogic.LibrarySync;

/// <summary>Keeps a listener's sync progress, the songs of its saved pages, and the library once it is complete.</summary>
public interface ILibrarySyncStore
{
    /// <summary>The saved progress, or null when no page was ever saved.</summary>
    Task<SyncProgress?> FindAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The track IDs of the pages saved so far by a sync that has not finished.</summary>
    Task<IReadOnlySet<string>> ReadTrackIdsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Saves one step, all or nothing. A complete sync also replaces the library: new songs are added, songs that
    /// were not read are removed, and of the others only the position changes.
    /// </summary>
    Task<SaveResult> SaveAsync(SyncStep step, CancellationToken cancellationToken);
}

public enum SaveResult
{
    Saved,

    /// <summary>The progress moved on from <see cref="SyncStep.ExpectedRevision"/>; nothing was saved.</summary>
    OutOfDate,

    /// <summary>The listener was deleted in the meantime; nothing was saved.</summary>
    ListenerGone,
}

/// <param name="Progress">The progress after the step.</param>
/// <param name="ExpectedRevision">The revision the step was made from.</param>
/// <param name="StartsOver">Whether the pages saved earlier are dropped first.</param>
/// <param name="Songs">The songs of the page.</param>
public sealed record SyncStep(SyncProgress Progress, Guid ExpectedRevision, bool StartsOver, IReadOnlyList<PositionedSong> Songs);
