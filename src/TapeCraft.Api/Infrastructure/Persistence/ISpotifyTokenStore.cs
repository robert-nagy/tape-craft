using TapeCraft.Domain;

namespace TapeCraft.Api.Infrastructure.Persistence;

/// <summary>
/// A listener's stored Spotify tokens, as the Spotify client reads and changes them. Changes apply only while the
/// refresh token they were made from is still the stored one, and return the tokens stored afterwards.
/// </summary>
public interface ISpotifyTokenStore
{
    /// <summary>The stored tokens, or null.</summary>
    Task<Token?> FindAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Takes the tokens Spotify granted for <paramref name="usedRefreshToken"/>. Never creates a row.</summary>
    Task<Token?> ReplaceAsync(Guid userId, string usedRefreshToken, SpotifyGrant grant, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Deletes the tokens that hold <paramref name="usedRefreshToken"/>.</summary>
    Task<Token?> DeleteAsync(Guid userId, string usedRefreshToken, CancellationToken cancellationToken);
}
