namespace TapeCraft.Domain;

/// <summary>The tokens Spotify grants when a listener signs in.</summary>
public sealed record SpotifyGrant(string AccessToken, string RefreshToken, int ExpiresInSeconds)
{
    // Never print the tokens, for example in a log line or a failed assertion.
    public override string ToString() => $"SpotifyGrant {{ ExpiresInSeconds = {ExpiresInSeconds} }}";
}

/// <summary>Who the listener is on Spotify.</summary>
public sealed record SpotifyProfile(string Id, string? DisplayName);

/// <summary>One page of a Spotify collection: some of its items, and how many it holds in all.</summary>
public sealed record SpotifyPage<T>(IReadOnlyList<T> Items, int Total);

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
