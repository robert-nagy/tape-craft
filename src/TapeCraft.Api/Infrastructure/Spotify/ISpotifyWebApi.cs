namespace TapeCraft.Api.Infrastructure.Spotify;

/// <summary>
/// The Spotify Web API on a listener's behalf. Expired access tokens are refreshed, rate limits waited out and
/// server errors retried.
/// </summary>
public interface ISpotifyWebApi
{
    /// <summary>Reads one resource or page.</summary>
    /// <param name="path">
    /// Relative to https://api.spotify.com/, such as <c>v1/me/tracks?offset=50</c>, or an absolute link there.
    /// </param>
    /// <exception cref="SpotifySignInRequiredException">The listener has to sign in again.</exception>
    /// <exception cref="SpotifyRateLimitedException">Spotify limits requests for longer than the call waits.</exception>
    /// <exception cref="SpotifyException">Spotify refused the request, kept failing or could not be reached.</exception>
    Task<T> GetAsync<T>(Guid userId, string path, CancellationToken cancellationToken);

    /// <summary>
    /// Reads a paged collection from <paramref name="startOffset"/> on. Each page is handed to
    /// <paramref name="storePage"/> before the next is asked for, so that a read that stopped can start again
    /// without asking for what is already stored. Fails as <see cref="GetAsync{T}"/> does.
    /// </summary>
    /// <param name="path">As for <see cref="GetAsync{T}"/>, without <c>limit</c> or <c>offset</c>.</param>
    /// <param name="startOffset">How far an earlier read got: the offset it last stored, or 0.</param>
    /// <param name="pageSize">How many items to ask for at once; Spotify sets a maximum for each collection.</param>
    /// <param name="storePage">
    /// Keeps the items, as Spotify returned them, and the offset after them. Keep both in one transaction.
    /// </param>
    Task ReadPagesAsync<T>(
        Guid userId, string path, int startOffset, int pageSize,
        Func<IReadOnlyList<T>, int, CancellationToken, Task> storePage, CancellationToken cancellationToken);
}
