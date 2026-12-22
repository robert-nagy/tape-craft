using System.Text.Json;
using TapeCraft.Api.Infrastructure.Spotify;
using TapeCraft.Domain;
using TapeCraft.UnitTests.SpotifyApi;

namespace TapeCraft.UnitTests.LibrarySync;

public sealed class SpotifyLikedSongsReaderTests
{
    private readonly SpotifyHarness _spotify = new();

    private Task<LikedSongsPage> Read(string body)
    {
        _spotify.Http.Answer(FakeSpotifyHttp.Json(body));
        return new SpotifyLikedSongsReader(_spotify.Api()).ReadPageAsync(_spotify.Ada, 50, 50, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Asks_for_one_page_and_keeps_only_the_five_details()
    {
        var page = await Read("""
            {"total":51,"next":null,"items":[{"added_at":"2026-01-01","track":{"id":"a","name":"Song","duration_ms":1000,"popularity":3,
              "artists":[{"name":"One","id":"x"},{"name":"Two"}],"album":{"name":"Album","images":[]}}}]}
            """);

        Assert.Equal("/v1/me/tracks?limit=50&offset=50", Assert.Single(_spotify.Http.Requests).Uri.PathAndQuery);
        Assert.Equal(51, page.Total);
        Assert.Equal("""{"SpotifyTrackId":"a","Name":"Song","DurationMs":1000,"ArtistNames":["One","Two"],"AlbumName":"Album"}""",
            JsonSerializer.Serialize(Assert.Single(page.Entries!)));
    }

    [Fact]
    public async Task Passes_on_what_is_missing_instead_of_failing_or_inventing_it()
    {
        var page = await Read("""{"total":4,"items":[null,{"track":null},{"track":{"id":"a","name":"Song"}},{"track":{"id":"b","artists":[null]}}]}""");

        Assert.Equal(4, page.Entries!.Count);
        Assert.Null(page.Entries[0]);
        Assert.Equal(new LikedSongEntry(null, null, null, null, null), page.Entries[1]);
        Assert.Null(page.Entries[2]!.DurationMs);
        Assert.Null(Assert.Single(page.Entries[3]!.ArtistNames!));
        Assert.Null((await Read("{}")).Entries);
    }
}
