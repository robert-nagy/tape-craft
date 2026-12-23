using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using TapeCraft.Domain;
using TapeCraft.UnitTests.Web;

namespace TapeCraft.UnitTests.LibrarySongs;

public sealed class LibrarySongsHttpTests : IAsyncLifetime
{
    private const string Path = "/api/library/songs";

    private readonly AppFactory _app = new();
    private HttpClient _browser = null!;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _browser = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var start = await _browser.GetAsync("/auth/spotify/sign-in", Cancel);
        var state = QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"].ToString();
        await _browser.GetAsync($"/auth/spotify/callback?code=the-code&state={state}", Cancel);
    }

    public async ValueTask DisposeAsync()
    {
        _browser.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task Answers_with_a_page_of_the_listeners_songs()
    {
        using var response = await _browser.GetAsync(Path + "?offset=100&limit=20", Cancel);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(
            """{"total":1,"songs":[{"spotifyTrackId":"saved","name":"Saved","artistNames":["Ada","Bob"],"albumName":"Album","durationMs":61000}]}""",
            await response.Content.ReadAsStringAsync(Cancel));
        Assert.Equal((_app.Store.LastUser!.Id, 100, 20), Assert.Single(_app.Songs.Reads));
    }

    [Fact]
    public async Task Starts_with_the_first_fifty_songs()
    {
        await _browser.GetStringAsync(Path, Cancel);

        Assert.Equal((_app.Store.LastUser!.Id, 0, 50), Assert.Single(_app.Songs.Reads));
    }

    [Theory]
    [InlineData(SyncPhase.Idle, 1)]
    [InlineData(SyncPhase.Partial, 2)]
    [InlineData(SyncPhase.RestartRequired, 2)]
    [InlineData(SyncPhase.Complete, 1)]
    public async Task Shows_the_songs_read_so_far_while_a_sync_is_unfinished(SyncPhase phase, int total)
    {
        _app.Songs.Phase = phase;

        using var page = JsonDocument.Parse(await _browser.GetStringAsync(Path, Cancel));

        Assert.Equal(total, page.RootElement.GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData("offset=-1", "offset")]
    [InlineData("offset=x", "offset")]
    [InlineData("offset=", "offset")]
    [InlineData("offset=99999999999", "offset")]
    [InlineData("offset=1&offset=2", "offset")]
    [InlineData("limit=0", "limit")]
    [InlineData("limit=51", "limit")]
    [InlineData("limit=1.5", "limit")]
    [InlineData("offset=-1&limit=0", "limit,offset")]
    public async Task An_invalid_page_is_refused_with_the_fields_at_fault(string query, string fields)
    {
        using var response = await _browser.GetAsync($"{Path}?{query}", Cancel);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancel));
        Assert.Equal("invalid_request", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(fields, string.Join(",", problem.RootElement.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order()));
        Assert.Empty(_app.Songs.Reads);
    }

    [Fact]
    public async Task Without_a_session_nothing_is_read()
    {
        using var stranger = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync(Path, Cancel)).StatusCode);
        Assert.Empty(_app.Songs.Reads);
    }
}
