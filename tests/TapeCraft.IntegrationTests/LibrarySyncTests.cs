using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using TapeCraft.Api.Infrastructure.Persistence;
using TapeCraft.Domain;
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
        using var browser = _app.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var start = await browser.GetAsync("/auth/spotify/sign-in", Cancel);
        var state = QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"];
        await browser.GetAsync($"/auth/spotify/callback?code=code&state={state}", Cancel);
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
        using var browser = _app.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var start = await browser.GetAsync("/auth/spotify/sign-in", Cancel);
        var state = QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"];
        await browser.GetAsync($"/auth/spotify/callback?code=code&state={state}", Cancel);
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
}
