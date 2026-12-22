using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.WebUtilities;
using TapeCraft.Api.Infrastructure.Persistence;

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

    public async Task ReadPagesAsync<T>(
        Guid userId, string path, int startOffset, int pageSize,
        Func<IReadOnlyList<T>, int, CancellationToken, Task> storePage, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(startOffset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);
        var offset = startOffset;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var address = QueryHelpers.AddQueryString(path, new Dictionary<string, string?> { ["limit"] = $"{pageSize}", ["offset"] = $"{offset}" });
            var page = await GetAsync<Page<T>>(userId, address, cancellationToken);
            // A missing total would read as 0 and end the read after one page.
            if (page is not { Items: { } items, Total: { } total and >= 0 })
                throw new SpotifyException($"Spotify returned an incomplete page at {offset}");
            if (items.Count == 0)
            {
                // Ending here with items left would pass off a partial read as a complete one.
                if (offset < total) throw new SpotifyException($"Spotify returned an empty page at {offset} of {total}");
                return;
            }

            offset += items.Count;
            await storePage(items, offset, cancellationToken);
            if (offset >= total) return;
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

    private sealed record Page<T>(IReadOnlyList<T>? Items, int? Total);
}
