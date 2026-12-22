using TapeCraft.Domain;

namespace TapeCraft.DomainLogic.LibrarySync;

/// <summary>Reads a listener's Liked Songs from Spotify.</summary>
public interface ILikedSongsReader
{
    /// <summary>
    /// Reads one page as Spotify sent it. Throws when Spotify refuses, limits requests, cannot be reached, or
    /// wants the listener to sign in again.
    /// </summary>
    Task<LikedSongsPage> ReadPageAsync(Guid userId, int offset, int limit, CancellationToken cancellationToken);
}
