using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TapeCraft.Api.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace TapeCraft.IntegrationTests;

public sealed class MigrationTests : IAsyncLifetime
{
    private static readonly string[] Tables = ["analysis", "library_sync_items", "library_syncs", "playlists", "tokens", "tracks", "users"];
    private readonly PostgreSqlContainer _database = Postgres.Create();

    public async ValueTask InitializeAsync() => await _database.StartAsync();

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    private async Task<List<string>> Query(string sql)
    {
        await using var connection = new NpgsqlConnection(_database.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
            rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(i => Convert.ToString(reader.GetValue(i)))));
        return rows;
    }

    private Task<List<string>> PublicTables() =>
        Query("SELECT tablename FROM pg_tables WHERE schemaname = 'public' AND tablename NOT LIKE '\\_\\_%' ORDER BY tablename");

    private async Task<(int Code, string Output)> Migrate()
    {
        await using var app = AppProcess.Start(Postgres.DatabaseUrl(_database), args: "migrate");
        var code = await app.WaitForExitAsync(TimeSpan.FromSeconds(60));
        return (code, app.Output);
    }

    private async Task MigrateTo(string migration)
    {
        await using var app = new AppFactory(Postgres.DatabaseUrl(_database));
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TapeCraftDbContext>().GetService<IMigrator>()
            .MigrateAsync(migration, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Adding_positions_keeps_finished_libraries_and_drops_unfinished_syncs()
    {
        await MigrateTo("AddLibrarySyncChecks");
        await Query("""
            INSERT INTO users (id, spotify_user_id, created_at)
            SELECT gen_random_uuid(), name, now() FROM unnest(ARRAY['finished', 'first-sync', 'second-sync', 'changed']) AS name;
            INSERT INTO tracks (id, user_id, spotify_track_id, name, duration_ms, artist_names, album_name)
            SELECT gen_random_uuid(), id, song, song, 1000, ARRAY['Artist'], 'Album' FROM users, unnest(ARRAY['a', 'b']) AS song
            WHERE spotify_user_id <> 'first-sync';
            INSERT INTO library_syncs (user_id, phase, revision, next_offset, total)
            SELECT id, CASE spotify_user_id WHEN 'finished' THEN 'complete' WHEN 'changed' THEN 'restartRequired' ELSE 'partial' END,
                gen_random_uuid(), CASE spotify_user_id WHEN 'finished' THEN 2 ELSE 50 END, CASE spotify_user_id WHEN 'finished' THEN 2 ELSE 120 END
            FROM users;
            INSERT INTO library_sync_items (user_id, spotify_track_id) SELECT id, 'a' FROM users WHERE spotify_user_id <> 'finished';
            """);
        const string revisions = "SELECT spotify_user_id, revision FROM library_syncs JOIN users ON id = user_id ORDER BY 1";
        var before = await Query(revisions);

        var result = await Migrate();

        Assert.True(result.Code == 0, result.Output);
        Assert.Empty(await Query("SELECT 1 FROM library_sync_items"));
        Assert.Equal("6", Assert.Single(await Query("SELECT count(*) FROM tracks WHERE position IS NULL")));
        // Who has a library is shown it again; the listener without one starts their sync again.
        Assert.Equal(
            ["changed|complete|2|2", "finished|complete|2|2", "second-sync|complete|2|2"],
            await Query("SELECT spotify_user_id, phase, next_offset, total FROM library_syncs JOIN users ON id = user_id ORDER BY 1"));
        // A page that was open during the update holds an old revision, which must no longer be accepted.
        var unchanged = Assert.Single(before.Intersect(await Query(revisions)));
        Assert.StartsWith("finished|", unchanged);

        await MigrateTo("AddLibrarySyncChecks");
        Assert.Empty(await Query("SELECT 1 FROM information_schema.columns WHERE column_name = 'position' AND table_schema = 'public'"));
        Assert.Equal("6", Assert.Single(await Query("SELECT count(*) FROM tracks")));
    }

    [Fact]
    public async Task Create_the_tables_once_and_change_nothing_when_run_again()
    {
        Assert.Empty(await PublicTables());

        var first = await Migrate();
        Assert.True(first.Code == 0, first.Output);
        Assert.Contains("Applied 6 migration(s)", first.Output);
        Assert.DoesNotContain("fail", first.Output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("warn", first.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Tables, await PublicTables());
        foreach (var table in new[] { "analysis", "playlists" })
            Assert.Equal(
                ["id|uuid|NO", "user_id|uuid|NO"],
                await Query($"SELECT column_name, data_type, is_nullable FROM information_schema.columns WHERE table_name = '{table}' ORDER BY 1"));
        // The five details of a song, its place in Liked Songs and nothing else (issues #4 and #18).
        Assert.Equal(
            ["album_name|text|NO", "artist_names|ARRAY|NO", "duration_ms|integer|NO", "id|uuid|NO", "name|text|NO", "position|integer|YES", "spotify_track_id|text|NO", "user_id|uuid|NO"],
            await Query("SELECT column_name, data_type, is_nullable FROM information_schema.columns WHERE table_name = 'tracks' ORDER BY 1"));
        Assert.Equal(
            ["album_name|text|YES", "artist_names|ARRAY|YES", "duration_ms|integer|YES", "name|text|YES", "position|integer|NO", "spotify_track_id|text|NO", "user_id|uuid|NO"],
            await Query("SELECT column_name, data_type, is_nullable FROM information_schema.columns WHERE table_name = 'library_sync_items' ORDER BY 1"));
        Assert.Equal(
            ["next_offset|integer|NO", "phase|text|NO", "revision|uuid|NO", "total|integer|YES", "user_id|uuid|NO"],
            await Query("SELECT column_name, data_type, is_nullable FROM information_schema.columns WHERE table_name = 'library_syncs' ORDER BY 1"));
        // No default owner: a row must say whom it belongs to.
        Assert.Empty(await Query("SELECT table_name FROM information_schema.columns WHERE table_name IN ('analysis', 'library_sync_items', 'library_syncs', 'playlists', 'tracks') AND column_default IS NOT NULL"));
        Assert.Equal(
            ["created_at|timestamp with time zone|NO", "display_name|text|YES", "id|uuid|NO", "spotify_user_id|text|NO"],
            await Query("SELECT column_name, data_type, is_nullable FROM information_schema.columns WHERE table_name = 'users' ORDER BY 1"));
        Assert.Equal(
            ["access_token|text|NO", "expires_at|timestamp with time zone|NO", "id|uuid|NO", "refresh_token|text|NO", "user_id|uuid|NO"],
            await Query("SELECT column_name, data_type, is_nullable FROM information_schema.columns WHERE table_name = 'tokens' ORDER BY 1"));
        Assert.Equal(
            ["tokens|ix_tokens_user_id", "tracks|ix_tracks_user_id_spotify_track_id", "users|ix_users_spotify_user_id"],
            await Query("SELECT tablename, indexname FROM pg_indexes WHERE schemaname = 'public' AND indexdef LIKE 'CREATE UNIQUE INDEX ix_%' ORDER BY 1"));
        Assert.Equal(
            ["fk_analysis_users_user_id|c", "fk_library_sync_items_users_user_id|c", "fk_library_syncs_users_user_id|c", "fk_playlists_users_user_id|c", "fk_tokens_users_user_id|c", "fk_tracks_users_user_id|c"],
            await Query("SELECT conname, confdeltype FROM pg_constraint WHERE contype = 'f' ORDER BY 1"));

        Assert.Equal(
            ["library_sync_items|ix_library_sync_items_user_id_position", "tracks|ix_tracks_user_id_position"],
            await Query("SELECT tablename, indexname FROM pg_indexes WHERE schemaname = 'public' AND indexname LIKE '%_position' ORDER BY 1"));

        var snapshot = await Query("SELECT table_name, column_name, data_type FROM information_schema.columns WHERE table_schema = 'public' ORDER BY 1, 2");
        var history = await Query("SELECT * FROM \"__EFMigrationsHistory\"");

        var second = await Migrate();
        Assert.True(second.Code == 0, second.Output);
        Assert.Contains("No migrations to run.", second.Output);
        Assert.DoesNotContain("fail", second.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(snapshot, await Query("SELECT table_name, column_name, data_type FROM information_schema.columns WHERE table_schema = 'public' ORDER BY 1, 2"));
        Assert.Equal(history, await Query("SELECT * FROM \"__EFMigrationsHistory\""));
    }
}
