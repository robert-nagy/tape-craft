namespace TapeCraft.Api.Infrastructure.Spotify;

/// <summary>Spotify refused a request or could not be reached. The message never holds a code or token.</summary>
public class SpotifyException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>No tokens are stored, or Spotify no longer accepts them: the listener has to sign in again.</summary>
public sealed class SpotifySignInRequiredException() : SpotifyException("The listener has to sign in with Spotify again");

/// <summary>Spotify limits the app's requests for longer than a call waits. Try again after <see cref="RetryAfter"/>.</summary>
public sealed class SpotifyRateLimitedException(TimeSpan retryAfter)
    : SpotifyException($"Spotify limits requests; try again in {Math.Ceiling(retryAfter.TotalSeconds)} seconds")
{
    public TimeSpan RetryAfter { get; } = retryAfter;
}
