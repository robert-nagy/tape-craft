using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;
using TapeCraft.Domain;
using TapeCraft.DomainLogic.SignIn;

namespace TapeCraft.Api.Infrastructure.Spotify;

/// <summary>Spotify over HTTP. Follows the authorization code flow with PKCE, which needs no client secret.</summary>
public sealed class SpotifyClient(HttpClient http, SignInConfig config, SpotifySender sender) : ISpotify
{
    public static readonly Uri AccountsBase = new("https://accounts.spotify.com/");
    public static readonly Uri ApiBase = new("https://api.spotify.com/");

    /// <summary>The one image server that Spotify documents. The content security policy lets the page load pictures from it.</summary>
    public const string ImageServer = "https://i.scdn.co";

    /// <summary>The top bar shows pictures 34 pixels wide, on screens with up to two dots per pixel.</summary>
    private const int SharpPictureWidth = 68;

    /// <summary>Only what the roadmap needs: read Liked Songs, read and save playlists (issue #3).</summary>
    public const string Scopes = "user-library-read playlist-modify-private playlist-modify-public playlist-read-private";

    public Uri AuthorizeUri(string state, string codeChallenge) => AuthorizeUri(config, state, codeChallenge);

    public static Uri AuthorizeUri(SignInConfig config, string state, string codeChallenge) =>
        new(QueryHelpers.AddQueryString(new Uri(AccountsBase, "authorize").ToString(), new Dictionary<string, string?>
        {
            ["client_id"] = config.ClientId,
            ["response_type"] = "code",
            ["redirect_uri"] = config.RedirectUri.ToString(),
            ["scope"] = Scopes,
            ["code_challenge_method"] = "S256",
            ["code_challenge"] = codeChallenge,
            ["state"] = state,
        }));

    public async Task<SpotifyGrant> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken cancellationToken)
    {
        const string what = "token request";
        // Not repeated after a server error: Spotify accepts an authorization code only once.
        using var response = await PostTokenAsync(
            new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = config.RedirectUri.ToString(),
                ["client_id"] = config.ClientId,
                ["code_verifier"] = codeVerifier,
            },
            what, repeatOnServerError: false, cancellationToken);
        var answer = await SpotifyAnswer.ReadAsync<TokenAnswer>(response, what, cancellationToken);
        if (string.IsNullOrEmpty(answer.AccessToken) || string.IsNullOrEmpty(answer.RefreshToken) || answer.ExpiresIn <= 0)
            throw new SpotifyException("Spotify's token answer is incomplete");
        return new SpotifyGrant(answer.AccessToken, answer.RefreshToken, answer.ExpiresIn);
    }

    /// <summary>
    /// New tokens for a refresh token, or null when Spotify no longer accepts it (<c>invalid_grant</c>). Spotify may
    /// return a new refresh token; when it does not, the grant holds the one that was used. Cancelling stops the
    /// waits between attempts, never an attempt in progress, whose answer may be the only copy of a new token.
    /// </summary>
    public async Task<SpotifyGrant?> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        const string what = "token refresh";
        using var response = await PostTokenAsync(
            new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken,
                ["client_id"] = config.ClientId,
            },
            what, repeatOnServerError: true, cancellationToken, finishAttempts: true);
        if (response.StatusCode == HttpStatusCode.BadRequest
            && await SpotifyAnswer.ErrorCodeAsync(response, CancellationToken.None) == "invalid_grant")
            return null;
        var answer = await SpotifyAnswer.ReadAsync<TokenAnswer>(response, what, CancellationToken.None);
        if (string.IsNullOrEmpty(answer.AccessToken) || answer.ExpiresIn <= 0)
            throw new SpotifyException("Spotify's token answer is incomplete");
        return new SpotifyGrant(
            answer.AccessToken, string.IsNullOrEmpty(answer.RefreshToken) ? refreshToken : answer.RefreshToken, answer.ExpiresIn);
    }

    public async Task<SpotifyProfile> GetProfileAsync(string accessToken, CancellationToken cancellationToken)
    {
        const string what = "profile request";
        using var response = await sender.SendAsync(
            http,
            () => new HttpRequestMessage(HttpMethod.Get, new Uri(ApiBase, "v1/me"))
            {
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", accessToken) },
            },
            what, repeatOnServerError: true, cancellationToken);
        var answer = await SpotifyAnswer.ReadAsync<ProfileAnswer>(response, what, cancellationToken);
        if (string.IsNullOrWhiteSpace(answer.Id)) throw new SpotifyException("Spotify's profile has no user ID");
        return new SpotifyProfile(answer.Id, string.IsNullOrWhiteSpace(answer.DisplayName) ? null : answer.DisplayName, PictureUrl(answer.Images));
    }

    /// <summary>The smallest picture that is large enough, or any other one; null when none is on Spotify's image server.</summary>
    private static string? PictureUrl(ProfileImage?[]? images)
    {
        var own = (images ?? []).OfType<ProfileImage>().Where(image => IsOnImageServer(image.Url)).ToArray();

        return (own.Where(image => image.Width >= SharpPictureWidth).MinBy(image => image.Width) ?? own.FirstOrDefault())?.Url;
    }

    private static bool IsOnImageServer(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.GetLeftPart(UriPartial.Authority) == ImageServer;

    private Task<HttpResponseMessage> PostTokenAsync(
        Dictionary<string, string> form, string what, bool repeatOnServerError, CancellationToken cancellationToken,
        bool finishAttempts = false) =>
        sender.SendAsync(
            http,
            () => new HttpRequestMessage(HttpMethod.Post, new Uri(AccountsBase, "api/token")) { Content = new FormUrlEncodedContent(form) },
            what, repeatOnServerError, cancellationToken, finishAttempts);

    private sealed record TokenAnswer(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);

    private sealed record ProfileAnswer(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("display_name")] string? DisplayName,
        [property: JsonPropertyName("images")] ProfileImage?[]? Images);

    private sealed record ProfileImage(
        [property: JsonPropertyName("url")] string? Url,
        [property: JsonPropertyName("width")] int? Width);
}
