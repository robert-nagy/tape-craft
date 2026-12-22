using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using TapeCraft.Api;
using TapeCraft.Api.Infrastructure.Persistence;
using TapeCraft.Api.Infrastructure.Spotify;
using TapeCraft.Domain;

namespace TapeCraft.UnitTests.SpotifyApi;

public sealed record Seen(HttpMethod Method, Uri Uri, string? Bearer, string Body)
{
    public bool IsTokenRequest => Uri.Host == "accounts.spotify.com";
}

/// <summary>Spotify at the HTTP boundary: records every request and answers with <see cref="Respond"/>.</summary>
public sealed class FakeSpotifyHttp : HttpMessageHandler
{
    public ConcurrentQueue<Seen> Requests { get; } = new();

    public Func<Seen, Task<HttpResponseMessage>> RespondAsync { get; set; } = _ => Task.FromResult(Json("{}"));

    public Func<Seen, HttpResponseMessage> Respond
    {
        set => RespondAsync = seen => Task.FromResult(value(seen));
    }

    /// <summary>Gives these answers in order.</summary>
    public void Answer(params HttpResponseMessage[] answers)
    {
        var queue = new ConcurrentQueue<HttpResponseMessage>(answers);
        Respond = seen => queue.TryDequeue(out var next) ? next : throw new InvalidOperationException("Unexpected request " + seen.Uri);
    }

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Status(int status) => Json("{}", (HttpStatusCode)status);

    public static HttpResponseMessage Expired() =>
        Json("""{"error":{"status":401,"message":"The access token expired"}}""", HttpStatusCode.Unauthorized);

    public static HttpResponseMessage TooMany(int? retryAfterSeconds)
    {
        var response = Status(429);
        if (retryAfterSeconds is { } seconds) response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
        return response;
    }

    public static HttpResponseMessage NewTokens(string access = "BQD-new", string? refresh = "AQD-new") =>
        Json(refresh is null
            ? $$"""{"access_token":"{{access}}","token_type":"Bearer","expires_in":3600}"""
            : $$"""{"access_token":"{{access}}","token_type":"Bearer","expires_in":3600,"refresh_token":"{{refresh}}"}""");

    public static HttpResponseMessage InvalidGrant() =>
        Json("""{"error":"invalid_grant","error_description":"Refresh token revoked"}""", HttpStatusCode.BadRequest);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var seen = new Seen(request.Method, request.RequestUri!, request.Headers.Authorization?.Parameter, body);
        Requests.Enqueue(seen);
        return await RespondAsync(seen).WaitAsync(cancellationToken);
    }
}

/// <summary>The token table in memory, with the same "only if unchanged" rules as the database.</summary>
public sealed class FakeTokenStore : ISpotifyTokenStore
{
    private readonly ConcurrentDictionary<Guid, (string Access, string Refresh, DateTimeOffset Now, int ExpiresIn)> _rows = new();

    public int Reads;

    public void Put(Guid userId, string access = "BQD-old", string refresh = "AQD-old") => _rows[userId] = (access, refresh, DateTimeOffset.UnixEpoch, 3600);

    public void Remove(Guid userId) => _rows.TryRemove(userId, out _);

    public Token? Row(Guid userId) =>
        _rows.TryGetValue(userId, out var row) ? Token.Issue(userId, new SpotifyGrant(row.Access, row.Refresh, row.ExpiresIn), row.Now) : null;

    public Task<Token?> FindAsync(Guid userId, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Reads);
        return Task.FromResult(Row(userId));
    }

    public Task<Token?> ReplaceAsync(Guid userId, string usedRefreshToken, SpotifyGrant grant, DateTimeOffset now, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Row(userId)?.RefreshToken == usedRefreshToken) _rows[userId] = (grant.AccessToken, grant.RefreshToken, now, grant.ExpiresInSeconds);
        return Task.FromResult(Row(userId));
    }

    public Task<Token?> DeleteAsync(Guid userId, string usedRefreshToken, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Row(userId)?.RefreshToken == usedRefreshToken) Remove(userId);
        return Task.FromResult(Row(userId));
    }
}

/// <summary>A clock the test moves, which tells the test about every wait the code starts.</summary>
public sealed class WatchedTime : FakeTimeProvider
{
    public Channel<TimeSpan> Waits { get; } = Channel.CreateUnbounded<TimeSpan>();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        if (dueTime > TimeSpan.Zero) Waits.Writer.TryWrite(dueTime);
        return timer;
    }

    /// <summary>The next wait the code starts.</summary>
    public async Task<TimeSpan> NextWait() =>
        await Waits.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
}

/// <summary>The real Spotify classes, wired to a fake HTTP boundary, token table and clock.</summary>
public sealed class SpotifyHarness
{
    public static readonly SignInConfig Config = new("clientid", new Uri("https://tape-craft.example/auth/spotify/callback"), "/keys");

    private readonly SpotifyRefreshLocks _locks = new();

    public SpotifyHarness()
    {
        Sender = new SpotifySender(Time, NullLogger<SpotifySender>.Instance, () => Random);
        Tokens.Put(Ada);
    }

    public Guid Ada { get; } = Guid.CreateVersion7();

    public WatchedTime Time { get; } = new();

    public FakeSpotifyHttp Http { get; } = new();

    public FakeTokenStore Tokens { get; } = new();

    /// <summary>What the jitter draws, from 0 to 1.</summary>
    public double Random { get; set; } = 0.5;

    public SpotifySender Sender { get; }

    public SpotifyClient Client() => new(new HttpClient(Http), Config, Sender);

    /// <summary>A new instance, as each request or job gets one; locks and rate limits are shared.</summary>
    public ISpotifyWebApi Api() => new SpotifyWebApi(
        new HttpClient(Http), Sender,
        new SpotifyTokenRefresher(Client(), Tokens, _locks, Time, NullLogger<SpotifyTokenRefresher>.Instance),
        Tokens);

    /// <summary>Runs <paramref name="work"/> to its end, passing every wait at once. Returns the waits.</summary>
    public async Task<List<TimeSpan>> Run(Task work)
    {
        var waits = new List<TimeSpan>();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!work.IsCompleted)
        {
            Assert.True(DateTime.UtcNow < deadline, "The work did not finish");
            if (Time.Waits.Reader.TryRead(out var wait))
            {
                waits.Add(wait);
                Time.Advance(wait);
            }
            else await Task.Delay(1, TestContext.Current.CancellationToken);
        }

        while (Time.Waits.Reader.TryRead(out var wait)) waits.Add(wait);
        await work;
        return waits;
    }
}
