using TapeCraft.Domain;

namespace TapeCraft.DomainLogic.SignIn;

/// <summary>Signs a listener in with the code Spotify sent back, and keeps who they are and their tokens.</summary>
public sealed class SignInService(ISpotify spotify, ISignInStore store, TimeProvider time)
{
    /// <summary>Where the listener approves TapeCraft on Spotify.</summary>
    public Uri AuthorizeUri(string state, string codeChallenge) => spotify.AuthorizeUri(state, codeChallenge);

    /// <summary>Throws, and keeps nothing, when Spotify or the database fails.</summary>
    public async Task<SignedInListener> SignInAsync(string code, string codeVerifier, CancellationToken cancellationToken)
    {
        var grant = await spotify.ExchangeCodeAsync(code, codeVerifier, cancellationToken);
        var profile = await spotify.GetProfileAsync(grant.AccessToken, cancellationToken);

        var user = await store.SaveSignInAsync(profile, grant, time.GetUtcNow(), cancellationToken);

        return new SignedInListener(user, profile.PictureUrl);
    }
}

/// <param name="PictureUrl">Passed on but not stored; null when Spotify has none.</param>
public sealed record SignedInListener(User User, string? PictureUrl);
