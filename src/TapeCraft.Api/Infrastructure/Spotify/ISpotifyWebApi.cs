using TapeCraft.Domain;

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
}
