using TapeCraft.Domain;

namespace TapeCraft.UnitTests.LibrarySync;

/// <summary>Made-up Liked Songs, named after their position.</summary>
public static class Songs
{
    public static LikedSongEntry Entry(string id) => new(id, "Name", 1000, ["Artist"], "Album");

    public static LikedSongsPage Page(int total, int offset, int count) =>
        new(total, Enumerable.Range(offset, count).Select(i => Entry($"song-{i}")).ToArray());

    public static HashSet<string> Ids(int offset, int count) => Enumerable.Range(offset, count).Select(i => $"song-{i}").ToHashSet();
}
