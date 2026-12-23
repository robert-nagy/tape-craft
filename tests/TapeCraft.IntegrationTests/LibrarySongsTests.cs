using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TapeCraft.Domain;
using TapeCraft.DomainLogic.LibrarySongs;
using TapeCraft.DomainLogic.LibrarySync;
using TapeCraft.DomainLogic.SignIn;
using Testcontainers.PostgreSql;

namespace TapeCraft.IntegrationTests;

/// <summary>Listing saved songs from PostgreSQL. The sync's store saves them, so that both agree on what is stored.</summary>
public sealed class LibrarySongsTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _database = Postgres.Create();
    private AppFactory _app = null!;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _database.StartAsync();
        await using var migrate = AppProcess.Start(Postgres.DatabaseUrl(_database), args: "migrate");
        Assert.Equal(0, await migrate.WaitForExitAsync(TimeSpan.FromSeconds(60)));
        _app = new AppFactory(Postgres.DatabaseUrl(_database));
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        await _database.DisposeAsync();
    }

    private async Task<T> With<TService, T>(Func<TService, Task<T>> use) where TService : notnull
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await use(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private async Task<Guid> Listener(string spotifyId) => (await With((ISignInStore store) => store.SaveSignInAsync(
        new SpotifyProfile(spotifyId, null), new SpotifyGrant("access", "refresh", 3600), DateTimeOffset.UtcNow, Cancel))).Id;

    /// <summary>Saves the next page of a sync of <paramref name="library"/>, starting over when asked.</summary>
    private async Task SyncPage(Guid userId, string[] library, bool start) =>
        Assert.Equal(SaveResult.Saved, await With(async (ILibrarySyncStore store) =>
        {
            var progress = await store.FindAsync(userId, Cancel) ?? SyncProgress.NotStarted(userId);
            var revision = progress.Revision;
            if (start) progress.StartOver();
            var read = start ? new HashSet<string>() : await store.ReadTrackIdsAsync(userId, Cancel);
            var entries = library.Skip(progress.NextOffset).Take(50)
                .Select(id => new LikedSongEntry(id, $"Name of {id}", 1000, ["Artist", id], $"Album of {id}")).ToArray();
            var page = progress.Read(new LikedSongsPage(library.Length, entries), read);

            return await store.SaveAsync(new SyncStep(progress, revision, start, page.Songs), Cancel);
        }));

    private Task<LibrarySongsPage> Page(Guid userId, int offset = 0, int limit = 50) =>
        With((LibrarySongsService service) => service.GetPageAsync(userId, offset, limit, Cancel));

    private static IEnumerable<string> Ids(LibrarySongsPage page) => page.Songs.Select(song => song.SpotifyTrackId);

    private static string[] Library(int count) => Enumerable.Range(0, count).Select(i => $"song-{i}").Reverse().ToArray();

    [Fact]
    public async Task Pages_through_the_library_in_Spotifys_order()
    {
        var ada = await Listener("ada");
        var library = Library(60);
        await SyncPage(ada, library, start: true);
        await SyncPage(ada, library, start: false);

        var first = await Page(ada);
        var last = await Page(ada, offset: 50);

        Assert.Equal((60, 60), (first.Total, last.Total));
        Assert.Equal(library, Ids(first).Concat(Ids(last)));
        var song = first.Songs[0];
        Assert.Equal(("Name of song-59", 1000, "Album of song-59"), (song.Name, song.DurationMs, song.AlbumName));
        Assert.Equal(["Artist", "song-59"], song.ArtistNames);
        Assert.Equal((60, 0), ((await Page(ada, offset: 60)).Total, (await Page(ada, offset: 60)).Songs.Count));
    }

    [Fact]
    public async Task A_second_sync_lists_its_own_songs_with_the_details_the_library_has()
    {
        var ada = await Listener("ada");
        await SyncPage(ada, ["old", "kept"], start: true);
        string[] library = ["new", "kept", .. Library(58)];
        await SyncPage(ada, library, start: true);

        var soFar = await Page(ada);

        Assert.Equal(50, soFar.Total);
        Assert.Equal(library[..50], Ids(soFar));
        Assert.All(soFar.Songs, song => Assert.Equal(($"Name of {song.SpotifyTrackId}", $"Album of {song.SpotifyTrackId}"), (song.Name, song.AlbumName)));

        // The earlier library is still saved until the sync is complete (AC-11).
        await using var connection = new NpgsqlConnection(_database.GetConnectionString());
        await connection.OpenAsync(Cancel);
        await using var command = new NpgsqlCommand("SELECT string_agg(spotify_track_id, ',' ORDER BY position) FROM tracks", connection);
        Assert.Equal("old,kept", await command.ExecuteScalarAsync(Cancel));
    }

    [Fact]
    public async Task A_sync_that_finishes_while_the_page_is_read_takes_no_songs_away()
    {
        var ada = await Listener("ada");
        var library = Library(60);
        await SyncPage(ada, library, start: true);

        var page = await With((ILibrarySongsStore store) => store.ReadAsync(ada, _ =>
        {
            // Between reading the phase and reading the songs, the last page arrives.
            Task.Run(() => SyncPage(ada, library, start: false), Cancel).GetAwaiter().GetResult();

            return SongSource.SyncedSoFar;
        }, 0, 50, Cancel));

        Assert.Equal((50, 50), (page.Total, page.Songs.Count));
        Assert.Equal(60, (await Page(ada)).Total);
    }

    [Fact]
    public async Task A_listener_never_gets_anothers_songs()
    {
        var (ada, bob, eve) = (await Listener("ada"), await Listener("bob"), await Listener("eve"));
        await SyncPage(ada, ["a", "shared"], start: true);
        await SyncPage(bob, Library(60), start: true);
        await SyncPage(eve, ["shared", "e"], start: true);

        Assert.Equal(["a", "shared"], Ids(await Page(ada)));
        Assert.Equal(50, (await Page(bob)).Total);
        Assert.Equal(["shared", "e"], Ids(await Page(eve)));
        Assert.Equal(0, (await Page(await Listener("new"))).Total);
    }

    [Fact]
    public async Task Songs_without_a_position_are_listed_in_a_fixed_order()
    {
        var ada = await Listener("ada");
        await SyncPage(ada, ["a", "b", "c", "d"], start: true);
        await using var connection = new NpgsqlConnection(_database.GetConnectionString());
        await connection.OpenAsync(Cancel);
        await using var forget = new NpgsqlCommand("UPDATE tracks SET position = NULL", connection);
        await forget.ExecuteNonQueryAsync(Cancel);

        var whole = Ids(await Page(ada)).ToArray();
        var pages = Ids(await Page(ada, 0, 2)).Concat(Ids(await Page(ada, 2, 2)));

        Assert.Equal(["a", "b", "c", "d"], whole.Order());
        Assert.Equal(whole, pages);
    }
}
