using TapeCraft.DomainLogic.LibrarySongs;

namespace TapeCraft.Api.Features.LibrarySongs;

/// <param name="Total">How many songs can be listed now.</param>
public sealed record LibrarySongsResponse(int Total, IReadOnlyList<SongResponse> Songs)
{
    public static LibrarySongsResponse From(LibrarySongsPage page) => new(page.Total, page.Songs
        .Select(song => new SongResponse(song.SpotifyTrackId, song.Name, song.ArtistNames, song.AlbumName, song.DurationMs))
        .ToArray());
}

public sealed record SongResponse(string SpotifyTrackId, string Name, IReadOnlyList<string> ArtistNames, string AlbumName, int DurationMs);
