using TapeCraft.Domain;

namespace TapeCraft.DomainLogic.SignIn;

/// <summary>
/// The calls TapeCraft makes to Spotify to sign a listener in: the Accounts service, and the Web API for the profile.
/// Methods throw when Spotify refuses or cannot be reached.
/// </summary>
public interface ISpotify
{
    /// <summary>Spotify's authorization page for this app, with PKCE (S256) and <paramref name="state"/>.</summary>
    Uri AuthorizeUri(string state, string codeChallenge);

    Task<SpotifyGrant> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken cancellationToken);

    Task<SpotifyProfile> GetProfileAsync(string accessToken, CancellationToken cancellationToken);
}
