namespace TapeCraft.Domain;

public sealed record LibrarySong(string SpotifyTrackId, string Name, int DurationMs, string[] ArtistNames, string AlbumName);

public sealed record ValidatedLibraryPage(int NextOffset, bool Complete);

public static class LibrarySyncRules
{
    public static ValidatedLibraryPage Validate(int offset, int total, IReadOnlyList<LibrarySong> songs, int pageSize)
    {
        if (offset < 0 || total < 0 || total > 10_000 || pageSize is < 1 or > 50 || offset > total ||
            songs.Count > pageSize || songs.Count != Math.Min(pageSize, total - offset) ||
            songs.Any(song => string.IsNullOrWhiteSpace(song.SpotifyTrackId) || string.IsNullOrWhiteSpace(song.Name) ||
                song.DurationMs < 0 || string.IsNullOrWhiteSpace(song.AlbumName) || song.ArtistNames is not { Length: > 0 } ||
                song.ArtistNames.Any(string.IsNullOrWhiteSpace)) ||
            songs.Select(song => song.SpotifyTrackId).Distinct(StringComparer.Ordinal).Count() != songs.Count)
            throw new ArgumentException("Spotify returned an invalid saved tracks page");

        var next = offset + songs.Count;
        return new ValidatedLibraryPage(next, next == total);
    }
}
