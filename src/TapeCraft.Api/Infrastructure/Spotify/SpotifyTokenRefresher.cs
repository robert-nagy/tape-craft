using System.Collections.Concurrent;
using TapeCraft.Api.Infrastructure.Persistence;

namespace TapeCraft.Api.Infrastructure.Spotify;

/// <summary>
/// One lock per listener, shared by the whole app: Spotify may revoke a refresh token once it is used, so two
/// calls must not spend the same one. The app runs as one container (ADR 0001).
/// </summary>
public sealed class SpotifyRefreshLocks
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();

    public SemaphoreSlim For(Guid userId) => _locks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
}

/// <summary>Gets a listener a new access token, or removes tokens Spotify no longer accepts.</summary>
public sealed class SpotifyTokenRefresher(
    SpotifyClient spotify, ISpotifyTokenStore tokens, SpotifyRefreshLocks locks, TimeProvider time, ILogger<SpotifyTokenRefresher> log)
{
    /// <summary>The access token to use instead of <paramref name="rejectedAccessToken"/>.</summary>
    /// <exception cref="SpotifySignInRequiredException">The listener has to sign in again.</exception>
    public async Task<string> RefreshAsync(Guid userId, string rejectedAccessToken, CancellationToken cancellationToken)
    {
        var listener = locks.For(userId);
        await listener.WaitAsync(cancellationToken);
        try
        {
            var stored = await tokens.FindAsync(userId, cancellationToken) ?? throw new SpotifySignInRequiredException();
            // Another call or a new sign-in has replaced the token already.
            if (stored.AccessToken != rejectedAccessToken) return stored.AccessToken;

            // The caller can still give up between attempts. Once Spotify answers, the result is saved whatever
            // the caller does: a new refresh token that is not saved is lost.
            var grant = await spotify.RefreshAsync(stored.RefreshToken, cancellationToken);
            var current = grant is null
                ? await tokens.DeleteAsync(userId, stored.RefreshToken, CancellationToken.None)
                : await tokens.ReplaceAsync(userId, stored.RefreshToken, grant, time.GetUtcNow(), CancellationToken.None);
            if (grant is null) log.LogWarning("Spotify no longer accepts the refresh token of user {UserId}", userId);
            // The tokens stored now: the new ones, those of a sign-in made meanwhile, or none.
            return current?.AccessToken ?? throw new SpotifySignInRequiredException();
        }
        finally
        {
            listener.Release();
        }
    }
}
