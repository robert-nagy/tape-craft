using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using Npgsql;
using Testcontainers.PostgreSql;

namespace TapeCraft.IntegrationTests;

/// <summary>Deleting one listener's data through the real app, Spotify client and PostgreSQL; only the network to Spotify is replaced.</summary>
public sealed class DeleteMyDataTests : IAsyncLifetime
{
    private static readonly string[] OwnedTables = ["tokens", "tracks", "analysis", "playlists"];

    private readonly PostgreSqlContainer _database = Postgres.Create();
    private readonly FakeSpotifyNetwork _spotify = new();
    private AppFactory _factory = null!;
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> _app = null!;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>Answers as Spotify would and records every request the app sends anywhere.</summary>
    private sealed class FakeSpotifyNetwork : HttpMessageHandler
    {
        public ConcurrentQueue<string> Requests { get; } = new();

        /// <summary>The Spotify user the next sign-in belongs to.</summary>
        public string Listener { get; set; } = "";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Enqueue($"{request.Method} {request.RequestUri}");
            object answer = request.RequestUri!.AbsolutePath == "/api/token"
                ? new { access_token = $"BQD-{Listener}", refresh_token = $"AQD-{Listener}", expires_in = 3600 }
                : new { id = Listener, display_name = Listener };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(answer) });
        }
    }

    public async ValueTask InitializeAsync()
    {
        await _database.StartAsync();
        await using var migrate = AppProcess.Start(Postgres.DatabaseUrl(_database), args: "migrate");
        var code = await migrate.WaitForExitAsync(TimeSpan.FromSeconds(60));
        Assert.True(code == 0, migrate.Output);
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

    private async Task<List<string>> Raw(string sql)
    {
        await using var connection = new NpgsqlConnection(_database.GetConnectionString());
        await connection.OpenAsync(Cancel);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Cancel);
        var rows = new List<string>();
        while (await reader.ReadAsync(Cancel))
            rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(i => Convert.ToString(reader.GetValue(i)))));
        return rows;
    }

    private HttpClient Browser(bool handleCookies = true) => _app.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = handleCookies,
    });

    private sealed record Listener(HttpClient Browser, string Id, string Cookie);

    /// <summary>Signs in a listener and gives them a token and two rows in each of the other tables.</summary>
    private async Task<Listener> ListenerWithData(string spotifyId)
    {
        _spotify.Listener = spotifyId;
        var browser = Browser();
        var start = await browser.GetAsync("/auth/spotify/sign-in", Cancel);
        var state = QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"].ToString();
        var callback = await browser.GetAsync($"/auth/spotify/callback?code=the-code&state={state}", Cancel);
        Assert.Equal("/", callback.Headers.Location?.OriginalString);
        var cookie = SetCookieHeaderValue.ParseList(callback.Headers.GetValues(HeaderNames.SetCookie).ToList())
            .Single(c => c.Name == "tapecraft.session");

        var id = Assert.Single(await Raw($"SELECT id FROM users WHERE spotify_user_id = '{spotifyId}'"));
        foreach (var table in new[] { "tracks", "analysis", "playlists" })
            await Raw(table == "tracks"
                ? $"INSERT INTO tracks (id, user_id, spotify_track_id, name, duration_ms, artist_names, album_name) VALUES (gen_random_uuid(), '{id}', 'one', 'One', 1000, ARRAY['Artist'], 'Album'), (gen_random_uuid(), '{id}', 'two', 'Two', 1000, ARRAY['Artist'], 'Album')"
                : $"INSERT INTO {table} (id, user_id) VALUES (gen_random_uuid(), '{id}'), (gen_random_uuid(), '{id}')");
        return new Listener(browser, id, $"{cookie.Name}={cookie.Value}");
    }

    /// <summary>Every row that belongs to the listener, whole, so that a changed row shows too.</summary>
    private async Task<List<string>> RowsOf(string id)
    {
        var rows = await Raw($"SELECT 'users', t::text FROM users t WHERE id = '{id}'");
        foreach (var table in OwnedTables)
            rows.AddRange(await Raw($"SELECT '{table}', t::text FROM {table} t WHERE user_id = '{id}' ORDER BY 2"));
        return rows;
    }

    private static Task<string> Session(HttpClient browser) => browser.GetStringAsync("/api/session", Cancel);

    [Fact]
    public async Task AC4_AC6_AC9_deletes_every_row_of_that_listener_and_no_other()
    {
        var ada = await ListenerWithData("ada");
        var bob = await ListenerWithData("bob");
        var bobsRows = await RowsOf(bob.Id);
        Assert.Equal(8, bobsRows.Count);
        Assert.Equal(8, (await RowsOf(ada.Id)).Count);

        var response = await ada.Browser.DeleteAsync("/api/my-data", Cancel);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await RowsOf(ada.Id));
        Assert.Equal(bobsRows, await RowsOf(bob.Id));
        Assert.Contains("\"signedIn\":true", await Session(bob.Browser));
    }

    [Fact]
    public async Task AC5_deletes_nothing_when_one_table_cannot_be_deleted()
    {
        var ada = await ListenerWithData("ada");
        var before = await RowsOf(ada.Id);
        // The last cascaded delete fails after others have run, so only a transaction keeps those rows.
        await Raw("CREATE FUNCTION refuse() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RAISE EXCEPTION ''refused''; END'");
        foreach (var table in OwnedTables)
        {
            await Raw($"CREATE TRIGGER refuse_delete BEFORE DELETE ON {table} FOR EACH ROW EXECUTE FUNCTION refuse()");

            var response = await ada.Browser.DeleteAsync("/api/my-data", Cancel);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal(before, await RowsOf(ada.Id));
            Assert.Contains("\"signedIn\":true", await Session(ada.Browser));
            await Raw($"DROP TRIGGER refuse_delete ON {table}");
        }
    }

    [Fact]
    public async Task AC7_the_old_session_stays_signed_out_even_after_signing_in_again()
    {
        var ada = await ListenerWithData("ada");
        Assert.Equal(HttpStatusCode.NoContent, (await ada.Browser.DeleteAsync("/api/my-data", Cancel)).StatusCode);

        var again = await ListenerWithData("ada");
        Assert.NotEqual(ada.Id, again.Id);

        using var stale = Browser(handleCookies: false);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/session");
        request.Headers.Add("Cookie", ada.Cookie);
        var answer = await (await stale.SendAsync(request, Cancel)).Content.ReadAsStringAsync(Cancel);
        Assert.Equal("""{"signedIn":false}""", answer);
    }

    [Fact]
    public async Task AC8_sends_spotify_nothing_while_deleting()
    {
        var ada = await ListenerWithData("ada");
        Assert.NotEmpty(_spotify.Requests); // The recorder sees the app's requests: signing in made some.
        _spotify.Requests.Clear();

        Assert.Equal(HttpStatusCode.NoContent, (await ada.Browser.DeleteAsync("/api/my-data", Cancel)).StatusCode);

        Assert.Empty(_spotify.Requests);
    }

    [Fact]
    public async Task Every_table_is_deleted_with_its_listener()
    {
        // A table added later must reference users, directly or through another table, with cascading deletes,
        // or "Delete my data" would leave its rows behind. List a table here only if it holds nothing about a listener.
        string[] withoutPersonalData = ["__EFMigrationsHistory"];

        var uncovered = await Raw("""
            WITH RECURSIVE owned(table_id) AS (
                SELECT 'public.users'::regclass::oid
                UNION
                SELECT c.conrelid FROM pg_constraint c
                JOIN owned ON c.confrelid = owned.table_id
                WHERE c.contype = 'f' AND c.confdeltype = 'c'
                  -- A nullable reference lets a row exist that no deletion reaches.
                  AND NOT EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid = c.conrelid AND a.attnum = ANY (c.conkey) AND NOT a.attnotnull)
            )
            SELECT t.relname FROM pg_class t
            JOIN pg_namespace n ON n.oid = t.relnamespace
            WHERE n.nspname = 'public' AND t.relkind IN ('r', 'p') AND t.oid NOT IN (SELECT table_id FROM owned)
            ORDER BY 1
            """);

        Assert.Equal(withoutPersonalData, uncovered);
    }
}
