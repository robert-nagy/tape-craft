using TapeCraft.Domain;

namespace TapeCraft.UnitTests;

public sealed class LibrarySyncRulesTests
{
    [Fact]
    public void A_full_page_advances_the_committed_count()
    {
        var page = LibrarySyncRules.Validate(0, 120, [Song("a"), Song("b")], 2);
        Assert.Equal(2, page.NextOffset);
        Assert.False(page.Complete);
    }

    [Fact]
    public void A_short_final_page_completes()
    {
        var page = LibrarySyncRules.Validate(100, 120, Enumerable.Range(0, 20).Select(i => Song($"song-{i}")).ToArray(), 50);
        Assert.True(page.Complete);
        Assert.Equal(120, page.NextOffset);
    }

    [Theory]
    [InlineData(-1, 120)]
    [InlineData(0, 10001)]
    public void Invalid_counts_fail(int offset, int total) =>
        Assert.Throws<ArgumentException>(() => LibrarySyncRules.Validate(offset, total, [Song("a")], 50));

    [Fact]
    public void Missing_track_data_fails() =>
        Assert.Throws<ArgumentException>(() => LibrarySyncRules.Validate(0, 1, [Song("")], 50));

    private static LibrarySong Song(string id) => new(id, "Name", 1000, ["Artist"], "Album");
}
