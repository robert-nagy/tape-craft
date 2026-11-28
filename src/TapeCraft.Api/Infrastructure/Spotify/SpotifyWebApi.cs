using System.Net;
using System.Net.Http.Headers;
using TapeCraft.Api.Infrastructure.Persistence;
using TapeCraft.Domain;

namespace TapeCraft.Api.Infrastructure.Spotify;

public sealed class SpotifyWebApi(HttpClient http, SpotifySender sender, SpotifyTokenRefresher refresher, ISpotifyTokenStore tokens)
    : ISpotifyWebApi
{
    private const string What = "Web API request";

    public async Task<T> GetAsync<T>(Guid userId, string path, CancellationToken cancellationToken)
    {
        var address = Address(path);
        var token = await tokens.FindAsync(userId, cancellationToken) ?? throw new SpotifySignInRequiredException();
        var response = await SendAsync(address, token.AccessToken, cancellationToken);
        try
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                var accessToken = await refresher.RefreshAsync(userId, token.AccessToken, cancellationToken);
                response.Dispose();
                // Once: a new token that is refused too would be refused again.
                response = await SendAsync(address, accessToken, cancellationToken);
            }
            return await SpotifyAnswer.ReadAsync<T>(response, What, cancellationToken);
        }
        finally
        {
            response.Dispose();
        }
    }

    /// <summary>The address <paramref name="path"/> names. The access token goes to the Web API and nowhere else.</summary>
    private static Uri Address(string path)
    {
        var address = new Uri(SpotifyClient.ApiBase, path);
        if (address.Scheme != Uri.UriSchemeHttps || address.Host != SpotifyClient.ApiBase.Host || !address.IsDefaultPort)
            throw new ArgumentException("The path must lead to the Spotify Web API", nameof(path));
        return address;
    }

    private Task<HttpResponseMessage> SendAsync(Uri address, string accessToken, CancellationToken cancellationToken) =>
        sender.SendAsync(
            http,
            () => new HttpRequestMessage(HttpMethod.Get, address) { Headers = { Authorization = new AuthenticationHeaderValue("Bearer", accessToken) } },
            What, repeatOnServerError: true, cancellationToken);
}
