namespace TapeCraft.Domain;

/// <summary>A liked song with everything TapeCraft keeps about it.</summary>
public sealed record LibrarySong(string SpotifyTrackId, string Name, int DurationMs, string[] ArtistNames, string AlbumName);

/// <summary>An entry of Liked Songs as Spotify sent it, so anything may be missing.</summary>
public sealed record LikedSongEntry(
    string? SpotifyTrackId, string? Name, int? DurationMs, IReadOnlyList<string?>? ArtistNames, string? AlbumName);

/// <summary>A page of Liked Songs as Spotify sent it, so anything may be missing.</summary>
/// <param name="Total">How many songs the whole library holds.</param>
public sealed record LikedSongsPage(int? Total, IReadOnlyList<LikedSongEntry?>? Entries);
