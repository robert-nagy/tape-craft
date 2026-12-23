namespace TapeCraft.Domain;

/// <summary>The tokens Spotify grants when a listener signs in.</summary>
public sealed record SpotifyGrant(string AccessToken, string RefreshToken, int ExpiresInSeconds)
{
    // Never print the tokens, for example in a log line or a failed assertion.
    public override string ToString() => $"SpotifyGrant {{ ExpiresInSeconds = {ExpiresInSeconds} }}";
}

/// <summary>Who the listener is on Spotify.</summary>
/// <param name="PictureUrl">A picture on Spotify's image server, or null when there is none.</param>
public sealed record SpotifyProfile(string Id, string? DisplayName, string? PictureUrl = null);
