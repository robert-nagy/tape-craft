using Microsoft.AspNetCore.WebUtilities;
using TapeCraft.Api.Infrastructure.Spotify;
using static TapeCraft.UnitTests.SpotifyApi.FakeSpotifyHttp;

namespace TapeCraft.UnitTests.SpotifyApi;

public sealed class PagedReadTests
{
    private readonly SpotifyHarness _spotify = new();
    private readonly List<(string Items, int Next)> _stored = [];

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static HttpResponseMessage Page(int total, params string[] items) =>
        Json($$"""{"items":[{{string.Join(",", items.Select(item => $"\"{item}\""))}}],"total":{{total}},"next":null}""");

    private Task Read(int start, string path = "v1/me/tracks", int pageSize = 2) =>
        _spotify.Api().ReadPagesAsync<string>(_spotify.Ada, path, start, pageSize, (items, next, _) =>
        {
            _stored.Add((string.Join(",", items), next));
            return Task.CompletedTask;
        }, Cancel);

    private IEnumerable<string> Asked => _spotify.Http.Requests.Select(request => request.Uri.PathAndQuery);

    [Fact]
    public async Task Stores_each_page_with_the_offset_to_continue_from()
    {
        _spotify.Http.Answer(Page(3, "a", "b"), Page(3, "c"));

        await Read(0);

        Assert.Equal(["/v1/me/tracks?limit=2&offset=0", "/v1/me/tracks?limit=2&offset=2"], Asked);
        Assert.Equal([("a,b", 2), ("c", 3)], _stored);
    }

    [Fact]
    public async Task Keeps_the_query_the_path_already_has()
    {
        _spotify.Http.Answer(Page(0));

        await Read(0, "v1/me/tracks?market=SE");

        Assert.Equal(["/v1/me/tracks?market=SE&limit=2&offset=0"], Asked);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 3)]
    [InlineData(5, 3)] // The collection shrank since the offset was saved.
    public async Task Stores_nothing_when_nothing_is_left(int start, int total)
    {
        _spotify.Http.Answer(Page(total));

        await Read(start);

        Assert.Equal(start.ToString(), QueryHelpers.ParseQuery(Assert.Single(_spotify.Http.Requests).Uri.Query)["offset"].ToString());
        Assert.Empty(_stored);
    }

    [Fact]
    public async Task Refuses_to_call_a_read_complete_that_stops_early()
    {
        _spotify.Http.Answer(Page(3, "a"), Page(3));

        var error = await Assert.ThrowsAsync<SpotifyException>(() => Read(0));

        Assert.Equal("Spotify returned an empty page at 1 of 3", error.Message);
        Assert.Equal([("a", 1)], _stored);
    }

    [Theory]
    [InlineData("""{"total":3}""")]
    [InlineData("""{"items":null,"total":3}""")]
    [InlineData("""{"items":["a"]}""")]
    [InlineData("""{"items":["a"],"total":null}""")]
    [InlineData("""{"items":["a"],"total":-1}""")]
    [InlineData("{}")]
    public async Task Refuses_a_page_without_its_items_or_total_and_stores_none_of_it(string body)
    {
        _spotify.Http.Answer(Json(body));

        var error = await Assert.ThrowsAsync<SpotifyException>(() => Read(0));

        Assert.Equal("Spotify returned an incomplete page at 0", error.Message);
        Assert.Empty(_stored);
    }

    [Fact]
    public async Task Reads_no_further_when_a_page_cannot_be_stored()
    {
        _spotify.Http.Answer(Page(3, "a"));

        await Assert.ThrowsAsync<IOException>(() => _spotify.Api().ReadPagesAsync<string>(
            _spotify.Ada, "v1/me/tracks", 0, 2, (_, _, _) => throw new IOException("disk full"), Cancel));

        Assert.Single(_spotify.Http.Requests);
    }

    [Fact]
    public async Task Stops_when_the_caller_gives_up()
    {
        _spotify.Http.Answer(Page(3, "a"));
        using var caller = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _spotify.Api().ReadPagesAsync<string>(
            _spotify.Ada, "v1/me/tracks", 0, 2, (_, _, _) => caller.CancelAsync(), caller.Token));

        Assert.Single(_spotify.Http.Requests);
    }

    [Theory]
    [InlineData(-1, 2)]
    [InlineData(0, 0)]
    public async Task Refuses_a_negative_offset_and_an_empty_page_size(int start, int pageSize)
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Read(start, pageSize: pageSize));

        Assert.Empty(_spotify.Http.Requests);
    }
}
