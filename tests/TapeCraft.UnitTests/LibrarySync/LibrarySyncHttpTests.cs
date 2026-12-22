using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;
using TapeCraft.Api.Infrastructure.Spotify;
using TapeCraft.Domain;
using TapeCraft.DomainLogic.LibrarySync;
using TapeCraft.UnitTests.Web;

namespace TapeCraft.UnitTests.LibrarySync;

public sealed class LibrarySyncHttpTests : IAsyncLifetime
{
    private const string Path = "/api/library/sync";
    private static readonly Guid Nothing = Guid.Empty;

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

    private static string Body(string action, Guid revision) => JsonSerializer.Serialize(new { action, revision });

    private async Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response)> Post(
        string body, string type = "application/json", params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Path) { Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue(type)) };
        foreach (var (name, value) in headers) request.Headers.Add(name, value);

        var response = await _browser.SendAsync(request, Cancel);
        var text = await response.Content.ReadAsStringAsync(Cancel);

        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement, response);
    }

    [Fact]
    public async Task Syncs_page_by_page_from_the_revision_of_the_last_answer()
    {
        var idle = JsonDocument.Parse(await _browser.GetStringAsync(Path, Cancel)).RootElement;
        Assert.Equal("""{"phase":"idle","stored":0,"total":null,"revision":"00000000-0000-0000-0000-000000000000"}""", idle.ToString());
        Assert.Empty(_app.Library.Offsets);

        var first = await Post(Body("start", Nothing));
        Assert.Equal(("partial", 50, 120), Read(first.Body));
        var second = await Post(Body("continue", first.Body.GetProperty("revision").GetGuid()));
        Assert.Equal(("partial", 100, 120), Read(second.Body));
        var third = await Post(Body("continue", second.Body.GetProperty("revision").GetGuid()));
        Assert.Equal(("complete", 120, 120), Read(third.Body));

        Assert.Equal([0, 50, 100], _app.Library.Offsets);
        Assert.Equal("no-store", third.Response.Headers.CacheControl?.ToString());

        static (string?, int, int) Read(JsonElement status) =>
            (status.GetProperty("phase").GetString(), status.GetProperty("stored").GetInt32(), status.GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData("""{"action":"stop","revision":"b25a300e-29ab-4cfd-a591-693a1c2aefe9"}""", "action", "Action must be start or continue.")]
    [InlineData("""{"revision":"b25a300e-29ab-4cfd-a591-693a1c2aefe9"}""", "action", "Action is required.")]
    [InlineData("""{"action":"start"}""", "revision", "Revision is required.")]
    [InlineData("""{"action":"start","revision":"x"}""", "revision", "This field is unknown or its value has the wrong type.")]
    [InlineData("""{"action":"start","revision":"b25a300e-29ab-4cfd-a591-693a1c2aefe9","user":1}""", "user", "This field is unknown or its value has the wrong type.")]
    [InlineData("{", "body", "The body must be a JSON object.")]
    [InlineData("", "body", "The body must be a JSON object.")]
    [InlineData("null", "body", "The body must be a JSON object.")]
    [InlineData("[]", "body", "The body must be a JSON object.")]
    public async Task An_invalid_request_is_refused_with_the_field_at_fault(string body, string field, string message)
    {
        var answer = await Post(body);

        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Equal("application/problem+json", answer.Response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("invalid_request", answer.Body.GetProperty("code").GetString());
        var error = Assert.Single(answer.Body.GetProperty("errors").EnumerateObject());
        Assert.Equal((field, message), (error.Name, error.Value[0].GetString()));
        Assert.Empty(_app.Library.Offsets);
    }

    [Fact]
    public async Task Only_JSON_is_read()
    {
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await Post(Body("start", Nothing), "text/plain")).Status);
        Assert.Empty(_app.Library.Offsets);
    }

    [Fact]
    public async Task Without_a_session_nothing_is_shown_or_read()
    {
        using var stranger = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync(Path, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsync(Path, new StringContent(Body("start", Nothing), Encoding.UTF8, "application/json"), Cancel)).StatusCode);
        Assert.Empty(_app.Library.Offsets);
    }

    [Theory]
    [InlineData("same-origin", null, HttpStatusCode.OK)]
    // Behind a TLS proxy the app itself sees another scheme and host than the browser does.
    [InlineData("same-origin", "https://tapecraft.example", HttpStatusCode.OK)]
    [InlineData("none", null, HttpStatusCode.OK)]
    [InlineData("same-site", "https://localhost", HttpStatusCode.Forbidden)]
    [InlineData("cross-site", "https://evil.example", HttpStatusCode.Forbidden)]
    // An older browser sends only Origin, which must be the public address of the app.
    [InlineData(null, "https://localhost", HttpStatusCode.OK)]
    [InlineData(null, "https://evil.example", HttpStatusCode.Forbidden)]
    [InlineData(null, "null", HttpStatusCode.Forbidden)]
    [InlineData(null, null, HttpStatusCode.OK)]
    public async Task Only_the_apps_own_pages_can_sync(string? fetchSite, string? origin, HttpStatusCode expected)
    {
        var headers = new List<(string, string)>();
        if (fetchSite is not null) headers.Add(("Sec-Fetch-Site", fetchSite));
        if (origin is not null) headers.Add(("Origin", origin));

        var answer = await Post(Body("start", Nothing), headers: [.. headers]);

        Assert.Equal(expected, answer.Status);
        if (expected == HttpStatusCode.OK) return;
        Assert.Equal("foreign_origin", answer.Body.GetProperty("code").GetString());
        Assert.Empty(_app.Library.Offsets);
    }

    [Fact]
    public async Task A_library_that_shrank_below_the_saved_songs_asks_for_a_restart()
    {
        var first = await Post(Body("start", Nothing));
        var second = await Post(Body("continue", first.Body.GetProperty("revision").GetGuid()));
        _app.Library.Read = _ => Task.FromResult(new LikedSongsPage(90, []));

        var third = await Post(Body("continue", second.Body.GetProperty("revision").GetGuid()));

        AssertProblem(third, HttpStatusCode.Conflict, "library_changed");
        Assert.Equal((SyncPhase.RestartRequired, 100), (_app.Library.Saved!.Phase, _app.Library.Saved.NextOffset));

        // Starting over from the reloaded status works.
        _app.Library.Read = offset => Task.FromResult(Songs.Page(40, offset, 40));
        Assert.Equal(HttpStatusCode.OK, (await Post(Body("start", _app.Library.Saved.Revision))).Status);
    }

    [Fact]
    public async Task An_outdated_revision_and_a_second_request_have_their_own_codes()
    {
        AssertProblem(await Post(Body("start", Guid.NewGuid())), HttpStatusCode.Conflict, "sync_out_of_date");
        AssertProblem(await Post(Body("continue", Nothing)), HttpStatusCode.Conflict, "sync_out_of_date");
        Assert.Empty(_app.Library.Offsets);

        var page = new TaskCompletionSource<LikedSongsPage>();
        _app.Library.Read = _ => page.Task;
        var running = Post(Body("start", Nothing));
        while (_app.Library.Offsets.Count == 0) await Task.Delay(5, Cancel);
        AssertProblem(await Post(Body("start", Nothing)), HttpStatusCode.Conflict, "sync_busy");

        page.SetResult(Songs.Page(1, 0, 1));
        Assert.Equal(HttpStatusCode.OK, (await running).Status);
    }

    [Fact]
    public async Task What_happens_while_Spotify_answers_is_noticed_when_the_page_is_saved()
    {
        _app.Library.SaveAnswer = SaveResult.OutOfDate;
        AssertProblem(await Post(Body("start", Nothing)), HttpStatusCode.Conflict, "sync_out_of_date");

        _app.Library.SaveAnswer = SaveResult.ListenerGone;
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(Body("start", Nothing))).Status);
    }

    [Fact]
    public async Task A_page_that_cannot_be_used_says_why_and_saves_nothing()
    {
        foreach (var (page, code) in new[]
        {
            (new LikedSongsPage(1, [null]), "spotify_page_unusable"),
            (new LikedSongsPage(1, [Songs.Entry("a") with { DurationMs = null }]), "spotify_page_unusable"),
            (new LikedSongsPage(1, [Songs.Entry("a") with { SpotifyTrackId = null }]), "track_unsupported"),
            (new LikedSongsPage(10_001, []), "library_too_large"),
        })
        {
            _app.Library.Read = _ => Task.FromResult(page);
            AssertProblem(await Post(Body("start", Nothing)), HttpStatusCode.BadGateway, code);
            Assert.Null(_app.Library.Saved);
        }
    }

    [Fact]
    public async Task Spotifys_failures_have_their_own_answers()
    {
        _app.Library.Read = _ => Task.FromException<LikedSongsPage>(new SpotifyRateLimitedException(TimeSpan.FromSeconds(29.2)));
        var limited = await Post(Body("start", Nothing));
        AssertProblem(limited, HttpStatusCode.TooManyRequests, "spotify_rate_limited");
        Assert.Equal(TimeSpan.FromSeconds(30), limited.Response.Headers.RetryAfter?.Delta);

        _app.Library.Read = _ => Task.FromException<LikedSongsPage>(new SpotifyException("secret detail"));
        AssertProblem(await Post(Body("start", Nothing)), HttpStatusCode.BadGateway, "spotify_failed");
    }

    /// <summary>How EF Core reports a server it cannot reach.</summary>
    private static InvalidOperationException Unreachable() =>
        new("secret detail", new NpgsqlException("secret detail", new SocketException()));

    [Fact]
    public async Task An_unreachable_database_is_a_temporary_failure()
    {
        _app.Library.StoreFailure = Unreachable();
        AssertProblem(await Post(Body("start", Nothing)), HttpStatusCode.ServiceUnavailable, "storage_unavailable");
        using var status = await _browser.GetAsync(Path, Cancel);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status.StatusCode);
    }

    [Fact]
    public async Task So_is_a_database_that_cannot_check_the_session()
    {
        _app.Accounts.LookupFailure = Unreachable();
        AssertProblem(await Post(Body("start", Nothing)), HttpStatusCode.ServiceUnavailable, "storage_unavailable");
        Assert.Empty(_app.Library.Offsets);
    }

    private static void AssertProblem((HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response) answer, HttpStatusCode status, string code)
    {
        Assert.Equal(status, answer.Status);
        Assert.Equal(code, answer.Body.ValueKind == JsonValueKind.Object ? answer.Body.GetProperty("code").GetString() : "no body");
        Assert.NotEmpty(answer.Body.GetProperty("detail").GetString()!);
        Assert.DoesNotContain("secret", answer.Body.ToString());
    }
}
