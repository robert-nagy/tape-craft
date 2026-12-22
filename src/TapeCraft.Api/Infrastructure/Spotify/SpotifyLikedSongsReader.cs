using System.Text.Json.Serialization;
using TapeCraft.Domain;
using TapeCraft.DomainLogic.LibrarySync;

namespace TapeCraft.Api.Infrastructure.Spotify;

/// <summary>Reads Liked Songs and passes on only what TapeCraft keeps. The domain decides whether a page is usable.</summary>
public sealed class SpotifyLikedSongsReader(ISpotifyWebApi spotify) : ILikedSongsReader
{
    public async Task<LikedSongsPage> ReadPageAsync(Guid userId, int offset, int limit, CancellationToken cancellationToken)
    {
        var page = await spotify.GetAsync<SavedPage>(userId, $"v1/me/tracks?limit={limit}&offset={offset}", cancellationToken);

        return new LikedSongsPage(page.Total, page.Items?.Select(ToEntry).ToArray());
    }

    private static LikedSongEntry? ToEntry(SavedItem? item) => item is null ? null : new LikedSongEntry(
        item.Track?.Id, item.Track?.Name, item.Track?.DurationMs,
        item.Track?.Artists?.Select(artist => artist?.Name).ToArray(), item.Track?.Album?.Name);

    private sealed record SavedPage(int? Total, SavedItem?[]? Items);

    private sealed record SavedItem(SavedTrack? Track);

    private sealed record SavedTrack(
        string? Id, string? Name, [property: JsonPropertyName("duration_ms")] int? DurationMs, SavedArtist?[]? Artists, SavedAlbum? Album);

    private sealed record SavedArtist(string? Name);

    private sealed record SavedAlbum(string? Name);
}
