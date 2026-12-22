namespace TapeCraft.Domain;

/// <summary>A track from a listener's Liked Songs, with its place there and the five details TapeCraft keeps about it.</summary>
public sealed class Track
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();

    /// <summary>The listener this record belongs to; it is deleted with them.</summary>
    public Guid UserId { get; private set; }

    /// <summary>The song's place in Liked Songs, from 0. Null until the next sync when it was synced before places were kept.</summary>
    public int? Position { get; private set; }

    public string SpotifyTrackId { get; private set; } = "";
    public string Name { get; private set; } = "";
    public int DurationMs { get; private set; }
    public string[] ArtistNames { get; private set; } = [];
    public string AlbumName { get; private set; } = "";

    public static Track FromSong(Guid userId, PositionedSong positioned) => FromSong(userId, positioned.Position, positioned.Song);

    private static Track FromSong(Guid userId, int position, LibrarySong song) => new()
    {
        UserId = userId, Position = position, SpotifyTrackId = song.SpotifyTrackId, Name = song.Name,
        DurationMs = song.DurationMs, ArtistNames = song.ArtistNames, AlbumName = song.AlbumName
    };
}
