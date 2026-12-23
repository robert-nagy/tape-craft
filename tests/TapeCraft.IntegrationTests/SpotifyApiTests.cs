using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TapeCraft.Api.Infrastructure.Persistence;
using TapeCraft.Api.Infrastructure.Spotify;
using TapeCraft.Domain;
using Testcontainers.PostgreSql;
using TapeCraft.DomainLogic.SignIn;

namespace TapeCraft.IntegrationTests;

/// <summary>The Spotify client in the real app, against PostgreSQL; Spotify is replaced at the HTTP boundary.</summary>
public sealed class SpotifyApiTests : IAsyncLifetime
{
    private static readonly SpotifyGrant OldGrant = new("BQD-old-access-secret", "AQD-old-refresh-secret", 3600);

    private readonly PostgreSqlContainer _database = Postgres.Create();
    private readonly string _keys = Directory.CreateTempSubdirectory("tape-craft-keys-").FullName;
    private readonly FakeSpotifyHttp _spotify = new();

    private sealed class FakeSpotifyHttp : HttpMessageHandler
    {
        public ConcurrentQueue<Uri> Requests { get; } = new();

        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } =
            request => throw new InvalidOperationException("Unexpected request " + request.RequestUri);

        public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Enqueue(request.RequestUri!);
            return Task.FromResult(Respond(request));
        }
    }

    private sealed record Profile(string Id);

    private sealed record Track(int Number);

    public async ValueTask InitializeAsync()
    {
        await _database.StartAsync();
        await using var migrate = AppProcess.Start(Postgres.DatabaseUrl(_database), args: "migrate");
        var code = await migrate.WaitForExitAsync(TimeSpan.FromSeconds(60));
        Assert.True(code == 0, migrate.Output);
    }

    public async ValueTask DisposeAsync()
    {
        await _database.DisposeAsync();
        Directory.Delete(_keys, recursive: true);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>Runs <paramref name="use"/> in a scope of a new app, as a request or job would after a restart.</summary>
    private async Task<T> InApp<T>(Func<IServiceProvider, Task<T>> use)
    {
        await using var factory = new AppFactory(Postgres.DatabaseUrl(_database), _keys);
        await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => _spotify))));
        await using var scope = app.Services.CreateAsyncScope();
        return await use(scope.ServiceProvider);
    }

    private Task<Guid> SignIn(string spotifyId, SpotifyGrant grant) => InApp(async services =>
        (await services.GetRequiredService<ISignInStore>()
            .SaveSignInAsync(new SpotifyProfile(spotifyId, null), grant, DateTimeOffset.UtcNow, Cancel)).Id);

    private static Task<Profile> Me(IServiceProvider services, Guid userId) =>
        services.GetRequiredService<ISpotifyWebApi>().GetAsync<Profile>(userId, "v1/me", Cancel);

    private async Task<NpgsqlConnection> Connect()
    {
        var connection = new NpgsqlConnection(_database.GetConnectionString());
        await connection.OpenAsync(Cancel);
        return connection;
    }

    private async Task<List<string>> Raw(string sql)
    {
        await using var connection = await Connect();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Cancel);
        var rows = new List<string>();
        while (await reader.ReadAsync(Cancel))
            rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(i => Convert.ToString(reader.GetValue(i)))));
        return rows;
    }

    private Task<List<string>> RawTokens(Guid userId) =>
        Raw($"SELECT access_token, refresh_token, expires_at FROM tokens WHERE user_id = '{userId}'");

    /// <summary>The old access token has expired; the token endpoint answers with <paramref name="refresh"/>.</summary>
    private void Expired(Func<HttpResponseMessage> refresh) => _spotify.Respond = request =>
        request.RequestUri!.Host == "accounts.spotify.com" ? refresh()
        : request.Headers.Authorization!.Parameter == "BQD-new-access-secret" ? FakeSpotifyHttp.Json("""{"id":"ada"}""")
        : FakeSpotifyHttp.Json("{}", HttpStatusCode.Unauthorized);

    private static HttpResponseMessage NewTokens() => FakeSpotifyHttp.Json(
        """{"access_token":"BQD-new-access-secret","refresh_token":"AQD-new-refresh-secret","expires_in":3600}""");

    [Fact]
    public async Task AC1_stores_the_refreshed_tokens_encrypted()
    {
        var ada = await SignIn("ada", OldGrant);
        var before = Assert.Single(await RawTokens(ada));
        Expired(NewTokens);

        var profile = await InApp(services => Me(services, ada));

        Assert.Equal("ada", profile.Id);
        Assert.Equal(3, _spotify.Requests.Count);
        var after = Assert.Single(await RawTokens(ada));
        Assert.NotEqual(before, after);
        Assert.DoesNotContain("-secret", after);
        // Another app instance reads the new tokens back.
        var token = await InApp(services => services.GetRequiredService<ISpotifyTokenStore>().FindAsync(ada, Cancel));
        Assert.Equal(("BQD-new-access-secret", "AQD-new-refresh-secret"), (token!.AccessToken, token.RefreshToken));
        Assert.InRange(token.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(58), DateTimeOffset.UtcNow.AddMinutes(61));
    }

    [Fact]
    public async Task AC1_saving_new_tokens_saves_nothing_else_the_caller_has_pending()
    {
        var ada = await SignIn("ada", OldGrant);
        Expired(NewTokens);

        await InApp(async services =>
        {
            services.GetRequiredService<TapeCraftDbContext>().Tracks.Add(TapeCraft.Domain.Track.FromSong(ada, new TapeCraft.Domain.PositionedSong(0, new TapeCraft.Domain.LibrarySong("one", "One", 1000, ["Artist"], "Album"))));
            return await Me(services, ada);
        });

        Assert.Equal(["0"], await Raw("SELECT count(*) FROM tracks"));
    }

    [Fact]
    public async Task AC2_deletes_the_tokens_of_that_listener_only_on_invalid_grant()
    {
        var ada = await SignIn("ada", OldGrant);
        var bob = await SignIn("bob", new SpotifyGrant("BQD-bob", "AQD-bob", 3600));
        var bobs = await RawTokens(bob);
        Expired(() => FakeSpotifyHttp.Json("""{"error":"invalid_grant"}""", HttpStatusCode.BadRequest));

        await Assert.ThrowsAsync<SpotifySignInRequiredException>(() => InApp(services => Me(services, ada)));

        Assert.Empty(await RawTokens(ada));
        Assert.Equal(bobs, await RawTokens(bob));
        Assert.Equal(["2"], await Raw("SELECT count(*) FROM users"));
    }

    [Fact]
    public async Task Leaves_tokens_alone_that_changed_since_the_refresh_token_was_used()
    {
        var ada = await SignIn("ada", OldGrant);
        var before = await RawTokens(ada);

        await InApp(async services =>
        {
            var store = services.GetRequiredService<ISpotifyTokenStore>();
            var replaced = await store.ReplaceAsync(ada, "AQD-earlier", new SpotifyGrant("BQD-x", "AQD-x", 60), DateTimeOffset.UtcNow, Cancel);
            var deleted = await store.DeleteAsync(ada, "AQD-earlier", Cancel);
            Assert.Equal(OldGrant.RefreshToken, replaced!.RefreshToken);
            Assert.Equal(OldGrant.RefreshToken, deleted!.RefreshToken);
            return true;
        });

        Assert.Equal(before, await RawTokens(ada));
    }

    [Fact]
    public async Task Never_creates_a_row_for_tokens_that_were_deleted()
    {
        var ada = await SignIn("ada", OldGrant);
        await Raw($"DELETE FROM tokens WHERE user_id = '{ada}'");

        await InApp(async services =>
        {
            var store = services.GetRequiredService<ISpotifyTokenStore>();
            Assert.Null(await store.ReplaceAsync(ada, OldGrant.RefreshToken, new SpotifyGrant("BQD-x", "AQD-x", 60), DateTimeOffset.UtcNow, Cancel));
            Assert.Null(await store.DeleteAsync(ada, OldGrant.RefreshToken, Cancel));
            Assert.Null(await store.FindAsync(ada, Cancel));
            return true;
        });

        Assert.Empty(await RawTokens(ada));
    }

    [Fact]
    public async Task A_sign_in_wins_when_the_tokens_are_deleted_while_it_saves()
    {
        var ada = await SignIn("ada", OldGrant);

        await InApp(async services =>
        {
            await using var deleter = await Connect();
            await using var transaction = await deleter.BeginTransactionAsync(Cancel);
            // Stands in for a refresh answered with invalid_grant: the sign-in still reads the row, then its update waits.
            await using (var delete = new NpgsqlCommand($"DELETE FROM tokens WHERE user_id = '{ada}'", deleter, transaction))
                await delete.ExecuteNonQueryAsync(Cancel);

            var signIn = services.GetRequiredService<ISignInStore>().SaveSignInAsync(
                new SpotifyProfile("ada", "Ada"), new SpotifyGrant("BQD-again", "AQD-again", 3600), DateTimeOffset.UtcNow, Cancel);
            await Task.Delay(500, Cancel);
            Assert.False(signIn.IsCompleted);
            await transaction.CommitAsync(Cancel);

            Assert.Equal(ada, (await signIn).Id);
            var token = await services.GetRequiredService<ISpotifyTokenStore>().FindAsync(ada, Cancel);
            Assert.Equal("AQD-again", token!.RefreshToken);
            return true;
        });

        Assert.Equal(["Ada"], await Raw("SELECT display_name FROM users"));
    }

    [Fact]
    public async Task A_sign_in_wins_when_the_listener_is_deleted_while_it_saves_their_first_tokens()
    {
        var ada = await SignIn("ada", OldGrant);
        await Raw($"DELETE FROM tokens WHERE user_id = '{ada}'");

        await InApp(async services =>
        {
            await using var deleter = await Connect();
            await using var transaction = await deleter.BeginTransactionAsync(Cancel);
            // Stands in for "delete my data" (#9): the sign-in still reads the listener, then its insert waits.
            await using (var delete = new NpgsqlCommand($"DELETE FROM users WHERE id = '{ada}'", deleter, transaction))
                await delete.ExecuteNonQueryAsync(Cancel);

            // The same profile as stored, so that the sign-in only adds tokens.
            var signIn = services.GetRequiredService<ISignInStore>().SaveSignInAsync(
                new SpotifyProfile("ada", null), new SpotifyGrant("BQD-again", "AQD-again", 3600), DateTimeOffset.UtcNow, Cancel);
            await Task.Delay(500, Cancel);
            Assert.False(signIn.IsCompleted);
            await transaction.CommitAsync(Cancel);

            var registered = (await signIn).Id;
            Assert.NotEqual(ada, registered);
            var token = await services.GetRequiredService<ISpotifyTokenStore>().FindAsync(registered, Cancel);
            Assert.Equal("AQD-again", token!.RefreshToken);
            return true;
        });

        Assert.Equal(["1|1"], await Raw("SELECT (SELECT count(*) FROM users), (SELECT count(*) FROM tokens)"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Waits_for_a_writer_that_holds_the_row_and_then_sees_its_change(bool replace)
    {
        var ada = await SignIn("ada", OldGrant);
        var bob = await SignIn("bob", new SpotifyGrant("BQD-bob", "AQD-bob", 3600));

        await InApp(async services =>
        {
            var store = services.GetRequiredService<ISpotifyTokenStore>();
            await using var writer = await Connect();
            await using var transaction = await writer.BeginTransactionAsync(Cancel);
            // Stands in for a sign-in that is replacing the row: Bob's ciphertext is another valid refresh token.
            await using (var update = new NpgsqlCommand(
                $"UPDATE tokens SET refresh_token = (SELECT refresh_token FROM tokens WHERE user_id = '{bob}') WHERE user_id = '{ada}'",
                writer, transaction))
                await update.ExecuteNonQueryAsync(Cancel);

            var change = replace
                ? store.ReplaceAsync(ada, OldGrant.RefreshToken, new SpotifyGrant("BQD-x", "AQD-x", 60), DateTimeOffset.UtcNow, Cancel)
                : store.DeleteAsync(ada, OldGrant.RefreshToken, Cancel);
            await Task.Delay(500, Cancel);
            Assert.False(change.IsCompleted);
            await transaction.CommitAsync(Cancel);

            Assert.Equal("AQD-bob", (await change)!.RefreshToken);
            Assert.Equal("AQD-bob", (await store.FindAsync(ada, Cancel))!.RefreshToken);
            return true;
        });
    }

    /// <summary>A stand-in for the library sync of #4: tracks and the offset saved together in PostgreSQL.</summary>
    private Task<bool> Sync(Guid userId) => InApp(async services =>
    {
        var api = services.GetRequiredService<ISpotifyWebApi>();
        var saved = int.Parse(Assert.Single(await Raw("SELECT next_offset FROM stand_in_sync")));
        await api.ReadPagesAsync<Track>(
            userId, "v1/me/tracks", saved, pageSize: 50,
            async (tracks, next, cancel) =>
            {
                await using var connection = await Connect();
                await using var command = new NpgsqlCommand(
                    "WITH added AS (INSERT INTO stand_in_tracks SELECT unnest(@numbers)) UPDATE stand_in_sync SET next_offset = @next",
                    connection);
                command.Parameters.AddWithValue("numbers", tracks.Select(track => track.Number).ToArray());
                command.Parameters.AddWithValue("next", next);
                await command.ExecuteNonQueryAsync(cancel);
            },
            Cancel);
        return true;
    });

    [Fact]
    public async Task AC5_a_sync_that_stopped_after_500_of_2000_tracks_continues_from_track_501_after_a_restart()
    {
        var ada = await SignIn("ada", OldGrant);
        await Raw("""
            CREATE TABLE stand_in_tracks (number int PRIMARY KEY);
            CREATE TABLE stand_in_sync (next_offset int NOT NULL);
            INSERT INTO stand_in_sync VALUES (0);
            """);
        var broken = true;
        _spotify.Respond = request =>
        {
            var offset = int.Parse(QueryHelpers.ParseQuery(request.RequestUri!.Query)["offset"].ToString());
            // 403 stops the sync at once; the unit tests cover stopping on server errors.
            if (broken && offset >= 500) return FakeSpotifyHttp.Json("{}", HttpStatusCode.Forbidden);
            var items = string.Join(",", Enumerable.Range(offset + 1, Math.Min(50, 2000 - offset)).Select(n => $$"""{"number":{{n}}}"""));
            return FakeSpotifyHttp.Json($$"""{"items":[{{items}}],"total":2000}""");
        };

        await Assert.ThrowsAsync<SpotifyException>(() => Sync(ada));
        Assert.Equal(["500|500"], await Raw("SELECT (SELECT count(*) FROM stand_in_tracks), next_offset FROM stand_in_sync"));

        _spotify.Requests.Clear();
        broken = false;
        await Sync(ada);

        Assert.Equal(30, _spotify.Requests.Count);
        Assert.StartsWith("?limit=50&offset=500", _spotify.Requests.First().Query);
        Assert.Equal(["2000|1|2000|2000"], await Raw(
            "SELECT count(*), min(number), max(number), (SELECT next_offset FROM stand_in_sync) FROM stand_in_tracks"));
    }
}
