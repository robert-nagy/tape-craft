using TapeCraft.Domain;

namespace TapeCraft.DomainLogic.LibrarySync;

public enum SyncAction
{
    /// <summary>Read the library from its first song.</summary>
    Start,

    /// <summary>Read the page after the saved ones.</summary>
    Continue,
}

public enum SyncResult
{
    /// <summary>The page is saved.</summary>
    Saved,

    /// <summary>Another request is syncing this library right now.</summary>
    Busy,

    /// <summary>The request was made from progress that is no longer current.</summary>
    OutOfDate,

    /// <summary>The listener deleted their data in the meantime; nothing was saved.</summary>
    ListenerGone,

    /// <summary>The library changed while it was read; only starting over helps.</summary>
    LibraryChanged,

    /// <summary>Spotify's page cannot be used; nothing was saved.</summary>
    PageUnusable,

    /// <summary>The page holds a track Spotify gives no ID for; nothing was saved.</summary>
    TrackUnsupported,

    /// <summary>The library holds more songs than TapeCraft keeps; nothing was saved.</summary>
    LibraryTooLarge,
}

/// <param name="Progress">The saved progress; null unless the page was saved.</param>
public sealed record SyncOutcome(SyncResult Result, SyncProgress? Progress = null);
