using TapeCraft.Domain;

namespace TapeCraft.UnitTests.LibrarySync;

public sealed class SyncProgressTests
{
    private static readonly HashSet<string> Nothing = [];

    [Fact]
    public void A_full_page_advances_the_saved_count()
    {
        var progress = Started();
        var before = progress.Revision;

        var result = progress.Read(Songs.Page(120, 0, 50), Nothing);

        Assert.Equal(PageVerdict.Accepted, result.Verdict);
        Assert.Equal(50, result.Songs.Count);
        Assert.Equal((SyncPhase.Partial, 50, 120), (progress.Phase, progress.NextOffset, progress.Total));
        Assert.NotEqual(before, progress.Revision);
    }

    [Fact]
    public void Songs_keep_their_place_in_the_whole_library()
    {
        var progress = Started();

        var first = progress.Read(Songs.Page(70, 0, 50), Nothing).Songs;
        var second = progress.Read(Songs.Page(70, 50, 20), Songs.Ids(0, 50)).Songs;

        Assert.Equal(Enumerable.Range(0, 70), first.Concat(second).Select(song => song.Position));
        Assert.Equal((50, "song-50"), (second[0].Position, second[0].Song.SpotifyTrackId));
    }

    [Fact]
    public void A_short_final_page_completes()
    {
        var progress = At(100, of: 120);

        Assert.Equal(PageVerdict.Accepted, progress.Read(Songs.Page(120, 100, 20), Songs.Ids(0, 100)).Verdict);

        Assert.Equal((SyncPhase.Complete, 120), (progress.Phase, progress.NextOffset));
    }

    [Fact]
    public void An_empty_library_completes_at_once()
    {
        var progress = Started();

        Assert.Equal(PageVerdict.Accepted, progress.Read(new LikedSongsPage(0, []), Nothing).Verdict);

        Assert.Equal((SyncPhase.Complete, 0, 0), (progress.Phase, progress.NextOffset, progress.Total));
    }

    [Fact]
    public void Starting_over_forgets_the_saved_pages()
    {
        var progress = At(50, of: 120);
        progress.StartOver();
        Assert.Equal((SyncPhase.Partial, 0, null), (progress.Phase, progress.NextOffset, progress.Total));
    }

    [Fact]
    public void A_changed_total_or_a_repeated_song_requires_a_restart()
    {
        var grown = At(50, of: 120);
        Assert.Equal(PageVerdict.LibraryChanged, grown.Read(Songs.Page(121, 50, 50), Songs.Ids(0, 50)).Verdict);
        Assert.Equal((SyncPhase.RestartRequired, 50), (grown.Phase, grown.NextOffset));

        var shifted = At(50, of: 120);
        Assert.Equal(PageVerdict.LibraryChanged, shifted.Read(Songs.Page(120, 49, 50), Songs.Ids(0, 50)).Verdict);
        Assert.Equal(SyncPhase.RestartRequired, shifted.Phase);
    }

    [Fact]
    public void Every_sign_of_a_changed_library_requires_a_restart()
    {
        var shrunk = At(100, of: 120);
        Assert.Equal(PageVerdict.LibraryChanged, shrunk.Read(new LikedSongsPage(90, []), Songs.Ids(0, 100)).Verdict);
        Assert.Equal(SyncPhase.RestartRequired, shrunk.Phase);

        var repeatedWithinAPage = Started();
        Assert.Equal(PageVerdict.LibraryChanged, repeatedWithinAPage.Read(new LikedSongsPage(2, [Songs.Entry("a"), Songs.Entry("a")]), Nothing).Verdict);

        // Fewer saved songs than the offset says: finishing would publish an incomplete library.
        var incomplete = At(100, of: 120);
        Assert.Equal(PageVerdict.LibraryChanged, incomplete.Read(Songs.Page(120, 100, 20), Songs.Ids(0, 99)).Verdict);
    }

    [Fact]
    public void A_library_over_the_limit_and_a_track_without_an_ID_have_their_own_verdicts()
    {
        Assert.Equal(PageVerdict.LibraryTooLarge, Started().Read(Songs.Page(SyncProgress.MaxSongs + 1, 0, 50), Nothing).Verdict);
        Assert.Equal(PageVerdict.TrackUnsupported, Started().Read(new LikedSongsPage(1, [Songs.Entry(" ")]), Nothing).Verdict);
        Assert.Equal(PageVerdict.TrackUnsupported, Started().Read(new LikedSongsPage(1, [new(null, null, null, null, null)]), Nothing).Verdict);
        Assert.Equal(PageVerdict.Accepted, Started().Read(Songs.Page(SyncProgress.MaxSongs, 0, 50), Nothing).Verdict);
    }

    public static TheoryData<string, LikedSongsPage> UnusablePages() => new()
    {
        { "no total", new LikedSongsPage(null, [Songs.Entry("a")]) },
        { "a negative total", new LikedSongsPage(-1, []) },
        { "no entries", new LikedSongsPage(1, null) },
        { "too few entries", new LikedSongsPage(2, [Songs.Entry("a")]) },
        { "a missing entry", new LikedSongsPage(1, [null]) },
        { "no name", new LikedSongsPage(1, [Songs.Entry("a") with { Name = " " }]) },
        { "no duration", new LikedSongsPage(1, [Songs.Entry("a") with { DurationMs = null }]) },
        { "a negative duration", new LikedSongsPage(1, [Songs.Entry("a") with { DurationMs = -1 }]) },
        { "no artists", new LikedSongsPage(1, [Songs.Entry("a") with { ArtistNames = [] }]) },
        { "an artist without a name", new LikedSongsPage(1, [Songs.Entry("a") with { ArtistNames = ["Artist", null] }]) },
        { "no album", new LikedSongsPage(1, [Songs.Entry("a") with { AlbumName = null }]) },
    };

    [Theory]
    [MemberData(nameof(UnusablePages))]
    public void An_unusable_page_changes_nothing(string why, LikedSongsPage page)
    {
        var progress = Started();

        var result = progress.Read(page, Nothing);

        Assert.True(result.Verdict == PageVerdict.Unusable, why);
        Assert.Empty(result.Songs);
        Assert.Equal((SyncPhase.Partial, 0, null), (progress.Phase, progress.NextOffset, progress.Total));
    }

    private static SyncProgress Started()
    {
        var progress = SyncProgress.NotStarted(Guid.CreateVersion7());
        progress.StartOver();

        return progress;
    }

    /// <summary>A sync that has saved the songs before <paramref name="offset"/>.</summary>
    private static SyncProgress At(int offset, int of)
    {
        var progress = Started();
        for (var at = 0; at < offset; at += SyncProgress.PageSize)
            Assert.Equal(PageVerdict.Accepted, progress.Read(Songs.Page(of, at, SyncProgress.PageSize), Songs.Ids(0, at)).Verdict);

        return progress;
    }
}
