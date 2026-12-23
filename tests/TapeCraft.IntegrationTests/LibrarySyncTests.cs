using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using TapeCraft.Api.Infrastructure.Persistence;
using TapeCraft.Domain;
using TapeCraft.DomainLogic.LibrarySync;
using Npgsql;
using Testcontainers.PostgreSql;

namespace TapeCraft.IntegrationTests;

public sealed class LibrarySyncTests : IAsyncLifetime
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private readonly PostgreSqlContainer _database = Postgres.Create();
    private readonly SpotifyNetwork _spotify = new();
    private AppFactory _factory = null!;
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> _app = null!;

    private sealed class SpotifyNetwork : HttpMessageHandler
    {
        public string[] Songs { get; set; } = ["a", "b", "c"];
        public List<int> Offsets { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            object body;
            if (path == "/api/token") body = new { access_token = "access", refresh_token = "refresh", expires_in = 3600 };
            else if (path == "/v1/me") body = new { id = "ada", display_name = "Ada" };
            else
            {
                var offset = int.Parse(QueryHelpers.ParseQuery(request.RequestUri.Query)["offset"]!);
                Offsets.Add(offset);
                body = new { total = Songs.Length, items = Songs.Skip(offset).Take(50).Select(id => new { track = new { id, name = id, duration_ms = 1000, artists = new[] { new { name = "Artist" } }, album = new { name = "Album" } } }) };
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) });
        }
    }

    public async ValueTask InitializeAsync()
    {
        await _database.StartAsync();
        await using var migrate = AppProcess.Start(Postgres.DatabaseUrl(_database), args: "migrate");
        Assert.Equal(0, await migrate.WaitForExitAsync(TimeSpan.FromSeconds(60)));
        _factory = new AppFactory(Postgres.DatabaseUrl(_database));
        _app = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.ConfigureHttpClientDefaults(http => http.ConfigurePrimaryHttpMessageHandler(() => _spotify))));
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        await _factory.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task Repeated_sync_reconciles_unliked_songs_without_duplicates()
    {
        using var browser = await SignIn();
        var initial = await browser.GetFromJsonAsync<Status>("/api/library/sync", Cancel);
        var first = await browser.PostAsJsonAsync("/api/library/sync", new { action = "start", revision = initial!.Revision }, Cancel);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var completed = await first.Content.ReadFromJsonAsync<Status>(Cancel);
        Assert.Equal(3, completed!.Stored);
        Assert.Equal("complete", completed.Phase);
        var before = await Tracks();
        _spotify.Songs = ["a", "c", "d"];
        var second = await browser.PostAsJsonAsync("/api/library/sync", new { action = "start", revision = completed.Revision }, Cancel);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal([0, 0], _spotify.Offsets);
        Assert.Equal(3, (await second.Content.ReadFromJsonAsync<Status>(Cancel))!.Stored);

        // The unliked song is gone, the new one is there, and the others are the same rows as before.
        var after = await Tracks();
        Assert.Equal(["a", "c", "d"], after.Select(track => track.SpotifyTrackId));
        Assert.Equal(before.Where(track => track.SpotifyTrackId != "b").Select(track => track.Id), after.Take(2).Select(track => track.Id));
    }

    [Fact]
    public async Task The_library_keeps_Spotifys_order_and_takes_the_new_one_at_the_next_sync()
    {
        _spotify.Songs = Enumerable.Range(0, 60).Select(i => $"song-{i}").Reverse().ToArray();
        using var browser = await SignIn();
        var first = await Saved(Post(browser, "start", Guid.Empty));
        var published = await Saved(Post(browser, "continue", first.Revision));
        Assert.Equal(_spotify.Songs, await InOrder());

        // One song is new, one is gone, and the others move.
        _spotify.Songs = ["new", "song-3", .. Enumerable.Range(10, 50).Select(i => $"song-{i}")];
        first = await Saved(Post(browser, "start", published.Revision));
        await Saved(Post(browser, "continue", first.Revision));

        Assert.Equal(_spotify.Songs, await InOrder());
        Assert.Equal(Enumerable.Range(0, 52), (await Tracks()).Select(track => track.Position!.Value).Order());

        async Task<IEnumerable<string>> InOrder() => (await Tracks()).OrderBy(track => track.Position).Select(track => track.SpotifyTrackId);
    }

    private async Task<Track[]> Tracks()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TapeCraftDbContext>().Tracks.AsNoTracking()
            .OrderBy(track => track.SpotifyTrackId).ToArrayAsync(Cancel);
    }

    private sealed record Status(string Phase, int Stored, int? Total, Guid Revision);

    [Fact]
    public async Task Resumes_after_two_pages_without_rereading_them()
    {
        _spotify.Songs = Enumerable.Range(0, 120).Select(i => $"song-{i}").ToArray();
        using var browser = await SignIn();
        var initial = await browser.GetFromJsonAsync<Status>("/api/library/sync", Cancel);
        var first = await browser.PostAsJsonAsync("/api/library/sync", new { action = "start", revision = initial!.Revision }, Cancel);
        var afterFirst = await first.Content.ReadFromJsonAsync<Status>(Cancel);
        Assert.Equal(50, afterFirst!.Stored);
        var second = await browser.PostAsJsonAsync("/api/library/sync", new { action = "continue", revision = afterFirst.Revision }, Cancel);
        var afterSecond = await second.Content.ReadFromJsonAsync<Status>(Cancel);
        Assert.Equal(100, afterSecond!.Stored);
        var third = await browser.PostAsJsonAsync("/api/library/sync", new { action = "continue", revision = afterSecond.Revision }, Cancel);
        var finished = await third.Content.ReadFromJsonAsync<Status>(Cancel);
        Assert.Equal("complete", finished!.Phase);
        Assert.Equal(120, finished.Stored);
        Assert.Equal([0, 50, 100], _spotify.Offsets);
    }

    private async Task<HttpClient> SignIn()
    {
        var browser = _app.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var start = await browser.GetAsync("/auth/spotify/sign-in", Cancel);
        var state = QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"];
        await browser.GetAsync($"/auth/spotify/callback?code=code&state={state}", Cancel);

        return browser;
    }

    private static Task<HttpResponseMessage> Post(HttpClient browser, string action, Guid revision) =>
        browser.PostAsJsonAsync("/api/library/sync", new { action, revision }, Cancel);

    private static async Task<Status> Saved(Task<HttpResponseMessage> answer)
    {
        using var response = await answer;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<Status>(Cancel))!;
    }

    private static async Task AssertProblem(Task<HttpResponseMessage> answer, HttpStatusCode status, string code)
    {
        using var response = await answer;
        Assert.Equal(status, response.StatusCode);
        Assert.Contains($"\"code\":\"{code}\"", await response.Content.ReadAsStringAsync(Cancel));
    }

    private static async Task<Status> Reload(HttpClient browser) => (await browser.GetFromJsonAsync<Status>("/api/library/sync", Cancel))!;

    [Fact]
    public async Task A_library_that_shrinks_during_a_sync_needs_a_restart_and_keeps_the_published_songs()
    {
        using var browser = await SignIn();
        var published = await Saved(Post(browser, "start", Guid.Empty));
        _spotify.Songs = Enumerable.Range(0, 120).Select(i => $"song-{i}").ToArray();
        var first = await Saved(Post(browser, "start", published.Revision));
        var second = await Saved(Post(browser, "continue", first.Revision));

        _spotify.Songs = _spotify.Songs[..90];
        await AssertProblem(Post(browser, "continue", second.Revision), HttpStatusCode.Conflict, "library_changed");

        var changed = await Reload(browser);
        Assert.Equal(("restartRequired", 100), (changed.Phase, changed.Stored));
        Assert.Equal(["a", "b", "c"], (await Tracks()).Select(track => track.SpotifyTrackId));

        var again = await Saved(Post(browser, "start", changed.Revision));
        Assert.Equal("complete", (await Saved(Post(browser, "continue", again.Revision))).Phase);
        Assert.Equal(90, (await Tracks()).Length);
    }

    [Fact]
    public async Task Saved_songs_that_do_not_match_the_progress_are_never_published()
    {
        _spotify.Songs = Enumerable.Range(0, 60).Select(i => $"song-{i}").ToArray();
        using var browser = await SignIn();
        var first = await Saved(Post(browser, "start", Guid.Empty));
        await using (var scope = _app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<TapeCraftDbContext>().LibrarySyncItems
                .Where(item => item.SpotifyTrackId == "song-7").ExecuteDeleteAsync(Cancel);

        await AssertProblem(Post(browser, "continue", first.Revision), HttpStatusCode.Conflict, "library_changed");

        Assert.Equal("restartRequired", (await Reload(browser)).Phase);
        Assert.Empty(await Tracks());
    }

    [Fact]
    public async Task A_database_that_goes_down_is_a_temporary_failure()
    {
        using var browser = await SignIn();
        await _database.StopAsync(Cancel);

        await AssertProblem(browser.GetAsync("/api/library/sync", Cancel), HttpStatusCode.ServiceUnavailable, "storage_unavailable");
        await AssertProblem(Post(browser, "start", Guid.Empty), HttpStatusCode.ServiceUnavailable, "storage_unavailable");
    }

    private async Task<SaveResult> Save(SyncStep step)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ILibrarySyncStore>().SaveAsync(step, Cancel);
    }

    [Fact]
    public async Task A_step_made_from_older_progress_or_for_a_deleted_listener_is_not_saved()
    {
        using var browser = await SignIn();
        var published = await Saved(Post(browser, "start", Guid.Empty));
        var before = await Tracks();
        var progress = SyncProgress.NotStarted(before[0].UserId);
        progress.StartOver();
        var page = progress.Read(new LikedSongsPage(1, [new LikedSongEntry("late", "Late", 1000, ["Artist"], "Album")]), new HashSet<string>());

        Assert.Equal(SaveResult.OutOfDate, await Save(new SyncStep(progress, Guid.NewGuid(), StartsOver: true, page.Songs)));
        Assert.Equal(published, await Reload(browser));
        Assert.Equal(before.Select(track => track.Id), (await Tracks()).Select(track => track.Id));

        await browser.DeleteAsync("/api/my-data", Cancel);
        Assert.Equal(SaveResult.ListenerGone, await Save(new SyncStep(progress, published.Revision, StartsOver: true, page.Songs)));
        Assert.Empty(await Tracks());
    }

    [Theory]
    [InlineData("INSERT INTO library_sync_items (user_id, position, spotify_track_id, name) SELECT id, 0, 'x', 'Half a song' FROM users", "ck_library_sync_items_details")]
    [InlineData("INSERT INTO library_sync_items (user_id, position, spotify_track_id, name, duration_ms, artist_names, album_name) SELECT id, 0, 'x', 'n', -1, '{a}', 'a' FROM users", "ck_library_sync_items_duration_ms")]
    [InlineData("INSERT INTO library_sync_items (user_id, position, spotify_track_id) SELECT id, -1, 'x' FROM users", "ck_library_sync_items_position")]
    [InlineData("UPDATE tracks SET duration_ms = -1", "ck_tracks_duration_ms")]
    [InlineData("UPDATE tracks SET position = -1", "ck_tracks_position")]
    public async Task The_database_refuses_half_a_song_and_negative_numbers(string sql, string constraint)
    {
        using var browser = await SignIn();
        await Saved(Post(browser, "start", Guid.Empty));
        await using var scope = _app.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<TapeCraftDbContext>().Database;

        var refusal = await Assert.ThrowsAsync<PostgresException>(() => database.ExecuteSqlRawAsync(sql.Replace("{a}", "{{a}}"), Cancel));

        Assert.Equal(constraint, refusal.ConstraintName);
    }
}
