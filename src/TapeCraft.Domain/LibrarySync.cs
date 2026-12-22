namespace TapeCraft.Domain;

public sealed record SyncStatus(string Phase, int Stored, int? Total, Guid Revision);

public sealed class LibrarySync
{
    public Guid UserId { get; set; }
    public string Phase { get; set; } = "partial";
    public Guid Revision { get; set; } = Guid.NewGuid();
    public int NextOffset { get; set; }
    public int? Total { get; set; }
}

public sealed class LibrarySyncItem
{
    public Guid UserId { get; set; }
    public string SpotifyTrackId { get; set; } = "";
    public string? Name { get; set; }
    public int? DurationMs { get; set; }
    public string[]? ArtistNames { get; set; }
    public string? AlbumName { get; set; }
}
