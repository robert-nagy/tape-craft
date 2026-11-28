using System.Collections.Concurrent;
using System.Net;

namespace TapeCraft.Api.Infrastructure.Spotify;

/// <summary>
/// Sends requests to Spotify, waiting out rate limits (HTTP 429) and repeating requests after server errors
/// (HTTP 5xx). One instance serves the whole app, because Spotify limits the app, not a listener.
/// </summary>
/// <param name="random">What the jitter draws, from 0 to 1.</param>
public sealed class SpotifySender(TimeProvider time, ILogger<SpotifySender> log, Func<double>? random = null)
{
    /// <summary>How often a repeatable request is sent while Spotify answers with a server error.</summary>
    public const int ServerErrorAttempts = 3;

    /// <summary>How many rate limits one call waits out.</summary>
    public const int RateLimitWaits = 5;

    /// <summary>A longer rate limit is reported to the caller instead of waited out.</summary>
    public static readonly TimeSpan LongestRateLimitWait = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan FirstBackoff = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LongestBackoff = TimeSpan.FromSeconds(30);

    private readonly Func<double> _random = random ?? Random.Shared.NextDouble;

    /// <summary>For each Spotify host that limited us: when, and for how long.</summary>
    private readonly ConcurrentDictionary<string, (long Since, TimeSpan Length)> _limits = new();

    /// <summary>The wait after the given number of failed attempts: 1 s, doubling, at most 30 s, with full jitter.</summary>
    public static TimeSpan Backoff(int failedAttempts, double random) => LongestPossibleBackoff(failedAttempts) * random;

    /// <summary>
    /// Returns the first answer that is neither a rate limit nor a server error; the caller disposes it.
    /// </summary>
    /// <param name="createRequest">A new request for every attempt, always to the same host.</param>
    /// <param name="what">Names the request in messages, such as "token refresh".</param>
    /// <param name="repeatOnServerError">False when sending the request twice could do harm.</param>
    /// <param name="finishAttempts">
    /// True when an answer must not be lost: the caller can then give up between attempts, but not during one.
    /// </param>
    /// <exception cref="SpotifyRateLimitedException">The rate limit is too long, or returned too often.</exception>
    /// <exception cref="SpotifyException">Server errors persisted, or Spotify could not be reached.</exception>
    public async Task<HttpResponseMessage> SendAsync(
        HttpClient http, Func<HttpRequestMessage> createRequest, string what, bool repeatOnServerError, CancellationToken cancellationToken,
        bool finishAttempts = false)
    {
        var rateLimits = 0;
        var serverErrors = 0;
        while (true)
        {
            using var request = createRequest();
            var host = request.RequestUri!.Host;
            await WaitForRateLimitAsync(host, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var response = await SendOnceAsync(http, request, what, finishAttempts ? CancellationToken.None : cancellationToken);
            var status = (int)response.StatusCode;
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                rateLimits++;
                var wait = RetryAfter(response) ?? LongestPossibleBackoff(rateLimits);
                response.Dispose();
                Limit(host, wait);
                log.LogWarning("Spotify limited the {Request}; no request to {Host} for {Seconds} s", what, host, wait.TotalSeconds);
                if (rateLimits > RateLimitWaits) throw new SpotifyRateLimitedException(wait);
            }
            else if (status >= 500)
            {
                response.Dispose();
                serverErrors++;
                if (!repeatOnServerError) throw new SpotifyException($"Spotify answered the {what} with {status}");
                if (serverErrors >= ServerErrorAttempts)
                    throw new SpotifyException($"Spotify answered the {what} with {status} on all {ServerErrorAttempts} attempts");
                log.LogWarning("Spotify answered the {Request} with {Status}; trying again", what, status);
                await DelayAsync(Backoff(serverErrors, _random()), cancellationToken);
            }
            else
            {
                return response;
            }
        }
    }

    private static TimeSpan LongestPossibleBackoff(int failedAttempts)
    {
        var seconds = FirstBackoff.TotalSeconds * Math.Pow(2, failedAttempts - 1);
        return TimeSpan.FromSeconds(Math.Min(seconds, LongestBackoff.TotalSeconds));
    }

    private static async Task<HttpResponseMessage> SendOnceAsync(
        HttpClient http, HttpRequestMessage request, string what, CancellationToken cancellationToken)
    {
        try
        {
            return await http.SendAsync(request, cancellationToken);
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new SpotifyException($"Spotify could not be reached for the {what}", error);
        }
    }

    /// <summary>The Retry-After header. A date is measured from Spotify's own clock when the answer states it.</summary>
    private TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        var wait = header?.Delta ?? header?.Date - (response.Headers.Date ?? time.GetUtcNow());
        return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
    }

    /// <summary>Remembers a limit, never shortening one that is already known.</summary>
    private void Limit(string host, TimeSpan length)
    {
        var limit = (Since: time.GetTimestamp(), Length: length);
        _limits.AddOrUpdate(host, limit, (_, known) => Remaining(known) > length ? known : limit);
    }

    private TimeSpan Remaining((long Since, TimeSpan Length) limit) => limit.Length - time.GetElapsedTime(limit.Since);

    private async Task WaitForRateLimitAsync(string host, CancellationToken cancellationToken)
    {
        // Read again after each wait: another call may have been given a longer limit meanwhile.
        while (_limits.TryGetValue(host, out var limit) && Remaining(limit) is var remaining && remaining > TimeSpan.Zero)
        {
            if (remaining > LongestRateLimitWait) throw new SpotifyRateLimitedException(remaining);
            await DelayAsync(remaining, cancellationToken);
        }
    }

    /// <summary>Rounded up to whole milliseconds, so that a wait is never cut short.</summary>
    private Task DelayAsync(TimeSpan wait, CancellationToken cancellationToken) =>
        Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling(wait.TotalMilliseconds)), time, cancellationToken);
}
