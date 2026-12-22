using System.Net.Http.Headers;
using Microsoft.Extensions.Logging.Abstractions;
using TapeCraft.Api.Infrastructure.Spotify;
using static TapeCraft.UnitTests.SpotifyApi.FakeSpotifyHttp;

namespace TapeCraft.UnitTests.SpotifyApi;

public sealed class RetryTests
{
    private readonly SpotifyHarness _spotify = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private sealed record Track(string Name);

    private static HttpResponseMessage Song() => Json("""{"name":"Song"}""");

    private Task<Track> Get(CancellationToken? cancel = null) =>
        _spotify.Api().GetAsync<Track>(_spotify.Ada, "v1/tracks/t1", cancel ?? Cancel);

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public async Task AC3_sends_nothing_until_retry_after_has_passed()
    {
        _spotify.Http.Answer(TooMany(7), Song());

        var call = Get();
        Assert.Equal(Seconds(7), await _spotify.Time.NextWait());
        _spotify.Time.Advance(Seconds(7) - TimeSpan.FromMilliseconds(1));
        Assert.False(call.IsCompleted);
        Assert.Single(_spotify.Http.Requests);

        _spotify.Time.Advance(TimeSpan.FromMilliseconds(1));
        await call.WaitAsync(Seconds(5), Cancel);
        Assert.Equal(2, _spotify.Http.Requests.Count);
    }

    [Fact]
    public async Task AC3_other_calls_wait_out_the_same_limit()
    {
        _spotify.Http.Answer(TooMany(7), Song(), Song());

        var first = Get();
        await _spotify.Time.NextWait();
        _spotify.Time.Advance(Seconds(3));
        var second = Get();
        Assert.Equal(Seconds(4), await _spotify.Time.NextWait());
        Assert.Single(_spotify.Http.Requests);

        _spotify.Time.Advance(Seconds(4));
        await Task.WhenAll(first, second).WaitAsync(Seconds(5), Cancel);
        Assert.Equal(3, _spotify.Http.Requests.Count);
    }

    /// <summary>Holds back the answers to the first two requests; later ones get a song.</summary>
    private (TaskCompletionSource<HttpResponseMessage> First, TaskCompletionSource<HttpResponseMessage> Second) TwoInFlight()
    {
        var first = new TaskCompletionSource<HttpResponseMessage>();
        var second = new TaskCompletionSource<HttpResponseMessage>();
        var requests = 0;
        _spotify.Http.RespondAsync = _ => Interlocked.Increment(ref requests) switch
        {
            1 => first.Task,
            2 => second.Task,
            _ => Task.FromResult(Song()),
        };
        return (first, second);
    }

    [Fact]
    public async Task AC3_a_later_shorter_limit_does_not_shorten_a_longer_one()
    {
        var (first, second) = TwoInFlight();
        var calls = Task.WhenAll(Get(), Get());

        first.SetResult(TooMany(7));
        Assert.Equal(Seconds(7), await _spotify.Time.NextWait());
        second.SetResult(TooMany(2));
        Assert.Equal(Seconds(7), await _spotify.Time.NextWait());
        _spotify.Time.Advance(Seconds(6));
        Assert.Equal(2, _spotify.Http.Requests.Count);

        _spotify.Time.Advance(Seconds(1));
        await calls.WaitAsync(Seconds(5), Cancel);
        Assert.Equal(4, _spotify.Http.Requests.Count);
    }

    [Fact]
    public async Task AC3_a_call_already_waiting_waits_on_when_the_limit_grows()
    {
        var (first, second) = TwoInFlight();
        var calls = Task.WhenAll(Get(), Get());

        first.SetResult(TooMany(2));
        Assert.Equal(Seconds(2), await _spotify.Time.NextWait());
        second.SetResult(TooMany(7));
        Assert.Equal(Seconds(7), await _spotify.Time.NextWait());
        _spotify.Time.Advance(Seconds(2));
        Assert.Equal(Seconds(5), await _spotify.Time.NextWait());
        Assert.Equal(2, _spotify.Http.Requests.Count);

        _spotify.Time.Advance(Seconds(5));
        await calls.WaitAsync(Seconds(5), Cancel);
        Assert.Equal(4, _spotify.Http.Requests.Count);
    }

    [Fact]
    public async Task AC3_reads_a_retry_after_date_against_spotifys_own_clock()
    {
        var spotifyNow = new DateTimeOffset(2031, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var limited = Status(429);
        limited.Headers.Date = spotifyNow;
        limited.Headers.RetryAfter = new RetryConditionHeaderValue(spotifyNow.AddSeconds(7));
        _spotify.Http.Answer(limited, Song());

        Assert.Equal([Seconds(7)], await _spotify.Run(Get()));
    }

    [Fact]
    public async Task AC3_waits_longer_each_time_when_spotify_names_no_time()
    {
        _spotify.Http.Answer(TooMany(null), TooMany(null), TooMany(null), Song());

        Assert.Equal([Seconds(1), Seconds(2), Seconds(4)], await _spotify.Run(Get()));
    }

    [Fact]
    public async Task AC3_gives_up_after_five_waits()
    {
        _spotify.Http.Respond = _ => TooMany(7);
        var call = Get();

        var error = await Assert.ThrowsAsync<SpotifyRateLimitedException>(() => _spotify.Run(call));

        Assert.Equal(Seconds(7), error.RetryAfter);
        Assert.Equal(6, _spotify.Http.Requests.Count);
    }

    [Fact]
    public async Task AC3_reports_a_limit_over_a_minute_and_sends_nothing_before_it_has_passed()
    {
        _spotify.Http.Answer(TooMany(61), Song());

        var error = await Assert.ThrowsAsync<SpotifyRateLimitedException>(() => Get());
        Assert.Equal(Seconds(61), error.RetryAfter);

        _spotify.Time.Advance(Seconds(0.5));
        error = await Assert.ThrowsAsync<SpotifyRateLimitedException>(() => Get());
        Assert.Equal(Seconds(60.5), error.RetryAfter);
        Assert.Single(_spotify.Http.Requests);

        _spotify.Time.Advance(Seconds(60.5));
        await Get();
        Assert.Equal(2, _spotify.Http.Requests.Count);
    }

    [Fact]
    public async Task A_limit_on_the_web_api_does_not_hold_up_the_accounts_service()
    {
        _spotify.Http.Answer(TooMany(61), NewTokens());
        await Assert.ThrowsAsync<SpotifyRateLimitedException>(() => Get());

        Assert.NotNull(await _spotify.Client().RefreshAsync("AQD-old", Cancel));
    }

    [Fact]
    public async Task A_caller_can_give_up_during_a_wait()
    {
        _spotify.Http.Answer(TooMany(7));
        using var caller = new CancellationTokenSource();

        var call = Get(caller.Token);
        await _spotify.Time.NextWait();
        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(Seconds(5), Cancel));
        Assert.Single(_spotify.Http.Requests);
    }

    [Theory]
    [InlineData(429)]
    [InlineData(503)]
    public async Task A_caller_can_give_up_while_a_refresh_waits_between_attempts(int status)
    {
        // Nothing has been granted yet, so nothing is lost, and the next call is free to refresh.
        _spotify.Http.Answer(Expired(), status == 429 ? TooMany(7) : Status(status), Expired(), NewTokens(), Song());
        using var caller = new CancellationTokenSource();

        var call = Get(caller.Token);
        await _spotify.Time.NextWait();
        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(Seconds(5), Cancel));
        Assert.Equal(2, _spotify.Http.Requests.Count);
        Assert.Equal("AQD-old", _spotify.Tokens.Row(_spotify.Ada)!.RefreshToken);
        await _spotify.Run(Get());
        Assert.Equal("AQD-new", _spotify.Tokens.Row(_spotify.Ada)!.RefreshToken);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public async Task AC4_backs_off_and_returns_the_result_of_a_later_attempt(int status)
    {
        _spotify.Http.Answer(Status(status), Status(status), Song());
        var call = Get();

        Assert.Equal([Seconds(0.5), Seconds(1)], await _spotify.Run(call));
        Assert.Equal("Song", (await call).Name);
    }

    [Fact]
    public async Task AC4_reports_the_failure_after_three_attempts()
    {
        _spotify.Http.Respond = _ => Status(503);
        _spotify.Random = 1;
        var call = Get();
        var waits = new List<TimeSpan>();

        var error = await Assert.ThrowsAsync<SpotifyException>(async () =>
        {
            waits.Add(await _spotify.Time.NextWait());
            _spotify.Time.Advance(waits[^1]);
            waits.Add(await _spotify.Time.NextWait());
            _spotify.Time.Advance(waits[^1]);
            await call.WaitAsync(Seconds(5), Cancel);
        });

        Assert.Equal("Spotify answered the Web API request with 503 on all 3 attempts", error.Message);
        Assert.Equal([Seconds(1), Seconds(2)], waits);
        Assert.Equal(3, _spotify.Http.Requests.Count);
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(2, 1, 2)]
    [InlineData(3, 1, 4)]
    [InlineData(5, 1, 16)]
    [InlineData(6, 1, 30)]
    [InlineData(1000, 1, 30)]
    [InlineData(6, 0.5, 15)]
    [InlineData(4, 0, 0)]
    public void AC4_backoff_starts_at_one_second_doubles_is_capped_and_takes_full_jitter(int failedAttempts, double random, double seconds) =>
        Assert.Equal(Seconds(seconds), SpotifySender.Backoff(failedAttempts, random));

    [Fact]
    public async Task AC4_draws_its_own_jitter()
    {
        var sender = new SpotifySender(_spotify.Time, NullLogger<SpotifySender>.Instance);
        _spotify.Http.Respond = _ => Status(503);
        var call = sender.SendAsync(new HttpClient(_spotify.Http), () => new HttpRequestMessage(HttpMethod.Get, SpotifyClient.ApiBase), "test request", true, Cancel);


        // A random wait of at most 1 and then 2 seconds, rounded up to whole milliseconds.
        foreach (var longest in new[] { Seconds(1), Seconds(2) })
        {
            var wait = await _spotify.Time.NextWait();
            Assert.InRange(wait, TimeSpan.FromMilliseconds(1), longest);
            _spotify.Time.Advance(wait);
        }

        await Assert.ThrowsAsync<SpotifyException>(() => call.WaitAsync(Seconds(5), Cancel));
    }

    [Fact]
    public async Task AC4_counts_server_errors_apart_from_rate_limits()
    {
        _spotify.Http.Answer(Status(503), TooMany(7), Status(503), Song());

        Assert.Equal([Seconds(0.5), Seconds(7), Seconds(1)], await _spotify.Run(Get()));
    }

    [Fact]
    public async Task AC4_repeats_a_token_refresh()
    {
        _spotify.Http.Answer(Expired(), Status(503), NewTokens(), Song());

        await _spotify.Run(Get());

        Assert.Equal(4, _spotify.Http.Requests.Count);
    }

    [Fact]
    public async Task AC4_repeats_the_profile_request_of_a_sign_in()
    {
        _spotify.Http.Answer(Status(503), Json("""{"id":"ada-id"}"""));

        await _spotify.Run(_spotify.Client().GetProfileAsync("BQD", Cancel));

        Assert.Equal(2, _spotify.Http.Requests.Count);
    }

    [Fact]
    public async Task Never_repeats_a_code_exchange_after_a_server_error_because_a_code_works_once()
    {
        _spotify.Http.Answer(Status(503));

        var error = await Assert.ThrowsAsync<SpotifyException>(() => _spotify.Client().ExchangeCodeAsync("c", "v", Cancel));

        Assert.Equal("Spotify answered the token request with 503", error.Message);
        Assert.Single(_spotify.Http.Requests);
    }

    [Fact]
    public async Task Repeats_a_code_exchange_that_was_rate_limited()
    {
        _spotify.Http.Answer(TooMany(2), NewTokens());

        Assert.Equal([Seconds(2)], await _spotify.Run(_spotify.Client().ExchangeCodeAsync("c", "v", Cancel)));
    }

    [Fact]
    public async Task Reports_a_network_failure_as_a_spotify_failure()
    {
        _spotify.Http.Respond = _ => throw new HttpRequestException("connection refused");

        var error = await Assert.ThrowsAsync<SpotifyException>(() => Get());

        Assert.Equal("Spotify could not be reached for the Web API request", error.Message);
        Assert.Single(_spotify.Http.Requests);
    }

    [Fact]
    public async Task Reports_a_timeout_as_a_spotify_failure()
    {
        var http = new HttpClient(_spotify.Http) { Timeout = TimeSpan.FromMilliseconds(50) };
        _spotify.Http.RespondAsync = _ => new TaskCompletionSource<HttpResponseMessage>().Task;

        var error = await Assert.ThrowsAsync<SpotifyException>(() =>
            _spotify.Sender.SendAsync(http, () => new HttpRequestMessage(HttpMethod.Get, SpotifyClient.ApiBase), "test request", true, Cancel));

        Assert.Equal("Spotify could not be reached for the test request", error.Message);
    }
}
