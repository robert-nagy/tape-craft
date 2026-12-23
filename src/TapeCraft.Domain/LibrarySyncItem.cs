namespace TapeCraft.Domain;

/// <summary>
/// A song read by a sync that has not finished. It holds the song's details only when the library does not
/// have the song yet.
/// </summary>
public sealed class LibrarySyncItem
{
    public Guid UserId { get; set; }

    /// <summary>The song's place in Liked Songs, from 0.</summary>
    public int Position { get; set; }

    public string SpotifyTrackId { get; set; } = "";

    public string? Name { get; set; }

    public int? DurationMs { get; set; }

    public string[]? ArtistNames { get; set; }

    public string? AlbumName { get; set; }
}
