using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using TapeCraft.Domain;
using static TapeCraft.UnitTests.SpotifyApi.FakeSpotifyHttp;

namespace TapeCraft.UnitTests.SpotifyApi;

/// <summary>AC-5 with a stand-in for the library sync of #4.</summary>
public sealed class BulkJobTests
{
    private const int Total = 2000;
    private readonly SpotifyHarness _spotify = new();
    private readonly List<int> _stored = [];
    private int _savedOffset;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private sealed record Track(int Number);

    private static int Offset(Seen request) => int.Parse(QueryHelpers.ParseQuery(request.Uri.Query)["offset"].ToString());

    /// <summary>Pages of 50 tracks numbered from 1; Spotify answers 503 from <paramref name="brokenFrom"/> on.</summary>
    private void Library(int brokenFrom = int.MaxValue) => _spotify.Http.Respond = request =>
    {
        var offset = Offset(request);
        if (offset >= brokenFrom) return Status(503);
        var items = Enumerable.Range(offset + 1, Math.Max(0, Math.Min(50, Total - offset))).Select(number => new Track(number));
        return Json(JsonSerializer.Serialize(new { items, total = Total }, JsonSerializerOptions.Web));
    };

    private Task Sync()
    {
        var api = _spotify.Api();
        return PagedRead.FromAsync<Track>(
            _savedOffset,
            (offset, cancel) => api.GetAsync<SpotifyPage<Track>>(_spotify.Ada, $"v1/me/tracks?limit=50&offset={offset}", cancel),
            (tracks, next, _) =>
            {
                _stored.AddRange(tracks.Select(track => track.Number));
                _savedOffset = next;
                return Task.CompletedTask;
            },
            Cancel);
    }

    [Fact]
    public async Task AC5_a_sync_that_stopped_after_500_of_2000_tracks_continues_from_track_501()
    {
        Library(brokenFrom: 500);
        await Assert.ThrowsAsync<SpotifyException>(() => _spotify.Run(Sync()));
        Assert.Equal((500, 500), (_stored.Count, _savedOffset));

        _spotify.Http.Requests.Clear();
        Library();
        await Sync();

        Assert.Equal(Enumerable.Range(0, 30).Select(page => 500 + page * 50), _spotify.Http.Requests.Select(Offset));
        Assert.Equal(Enumerable.Range(1, Total), _stored);
    }
}
