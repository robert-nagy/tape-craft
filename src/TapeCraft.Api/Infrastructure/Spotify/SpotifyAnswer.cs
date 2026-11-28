using System.Text.Json;
using TapeCraft.Domain;

namespace TapeCraft.Api.Infrastructure.Spotify;

/// <summary>Reads Spotify's answers. A refusal's body may echo the request, so only its status is reported.</summary>
internal static class SpotifyAnswer
{
    public static async Task<T> ReadAsync<T>(HttpResponseMessage response, string what, CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode) throw new SpotifyException($"Spotify answered the {what} with {(int)response.StatusCode}");
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new SpotifyException($"Spotify answered the {what} with an empty body");
        }
        catch (JsonException error)
        {
            throw new SpotifyException($"Spotify answered the {what} with a body that cannot be read", error);
        }
    }

    /// <summary>The Accounts service's error code, such as <c>invalid_grant</c>, or null.</summary>
    public static async Task<string?> ErrorCodeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            return body.ValueKind == JsonValueKind.Object && body.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String
                ? error.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
