using System.Net;
using Microsoft.AspNetCore.WebUtilities;
using TapeCraft.Domain;
using static TapeCraft.UnitTests.SpotifyApi.FakeSpotifyHttp;

namespace TapeCraft.UnitTests.SpotifyApi;

public sealed class TokenRefreshTests
{
    private readonly SpotifyHarness _spotify = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private sealed record Track(string Name);

    private Task<Track> Get(string path = "v1/tracks/t1") => _spotify.Api().GetAsync<Track>(_spotify.Ada, path, Cancel);

    private IEnumerable<Seen> TokenRequests => _spotify.Http.Requests.Where(request => request.IsTokenRequest);

    /// <summary>The old access token has expired; refreshing gives a working one.</summary>
    private void ExpiredThenRefreshable() => _spotify.Http.Respond = seen =>
        seen.IsTokenRequest ? NewTokens() : seen.Bearer == "BQD-new" ? Json("""{"name":"Song"}""") : Expired();

    [Fact]
    public async Task Calls_the_web_api_with_the_stored_access_token()
    {
        _spotify.Http.Answer(Json("""{"name":"Song"}"""));

        Assert.Equal(new Track("Song"), await Get());

        var request = Assert.Single(_spotify.Http.Requests);
        Assert.Equal((HttpMethod.Get, "https://api.spotify.com/v1/tracks/t1", "BQD-old"), (request.Method, request.Uri.ToString(), request.Bearer));
    }

    [Fact]
    public async Task AC1_refreshes_an_expired_token_and_returns_the_result_of_one_retry()
    {
        ExpiredThenRefreshable();

        Assert.Equal(new Track("Song"), await Get());

        Assert.Equal(["BQD-old", null, "BQD-new"], _spotify.Http.Requests.Select(request => request.Bearer));
        var refresh = Assert.Single(TokenRequests);
        Assert.Equal((HttpMethod.Post, "https://accounts.spotify.com/api/token"), (refresh.Method, refresh.Uri.ToString()));
        Assert.Equal(
            new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = "AQD-old", ["client_id"] = "clientid" },
            QueryHelpers.ParseQuery(refresh.Body).ToDictionary(pair => pair.Key, pair => pair.Value.ToString()));
        var stored = _spotify.Tokens.Row(_spotify.Ada)!;
        Assert.Equal(("BQD-new", "AQD-new", _spotify.Time.GetUtcNow().AddHours(1)), (stored.AccessToken, stored.RefreshToken, stored.ExpiresAt));
    }

    [Fact]
    public async Task AC1_keeps_the_refresh_token_when_spotify_returns_no_new_one()
    {
        _spotify.Http.Answer(Expired(), NewTokens(refresh: null), Json("""{"name":"Song"}"""));

        await Get();

        var stored = _spotify.Tokens.Row(_spotify.Ada)!;
        Assert.Equal(("BQD-new", "AQD-old"), (stored.AccessToken, stored.RefreshToken));
    }

    [Fact]
    public async Task AC1_retries_only_once_and_keeps_the_tokens_when_the_new_one_is_rejected_too()
    {
        _spotify.Http.Answer(Expired(), NewTokens(), Expired());

        var error = await Assert.ThrowsAsync<SpotifyException>(() => Get());

        Assert.Equal("Spotify answered the Web API request with 401", error.Message);
        Assert.Equal(3, _spotify.Http.Requests.Count);
        Assert.Equal("BQD-new", _spotify.Tokens.Row(_spotify.Ada)!.AccessToken);
    }

    [Fact]
    public async Task AC1_calls_that_run_together_refresh_the_token_once()
    {
        var release = new TaskCompletionSource();
        _spotify.Http.RespondAsync = async seen =>
        {
            if (!seen.IsTokenRequest) return seen.Bearer == "BQD-new" ? Json("""{"name":"Song"}""") : Expired();
            await release.Task;
            return NewTokens();
        };

        var first = Get();
        var second = Get();
        release.SetResult();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5), Cancel);

        Assert.Single(TokenRequests);
    }

    [Fact]
    public async Task AC1_uses_a_token_that_was_replaced_since_the_request_without_refreshing()
    {
        _spotify.Http.Respond = seen =>
        {
            if (seen.Bearer == "BQD-old")
            {
                // A new sign-in lands while Spotify answers.
                _spotify.Tokens.Put(_spotify.Ada, "BQD-signed-in", "AQD-signed-in");
                return Expired();
            }
            return Json("""{"name":"Song"}""");
        };

        await Get();

        Assert.Equal(["BQD-old", "BQD-signed-in"], _spotify.Http.Requests.Select(request => request.Bearer));
    }

    [Fact]
    public async Task AC1_saves_a_new_token_even_when_the_caller_gives_up_during_the_refresh()
    {
        using var caller = new CancellationTokenSource();
        var release = new TaskCompletionSource();
        _spotify.Http.RespondAsync = async seen =>
        {
            if (!seen.IsTokenRequest) return Expired();
            await release.Task;
            return NewTokens();
        };

        var call = _spotify.Api().GetAsync<Track>(_spotify.Ada, "v1/tracks/t1", caller.Token);
        await caller.CancelAsync();
        release.SetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(TimeSpan.FromSeconds(5), Cancel));
        Assert.Equal("AQD-new", _spotify.Tokens.Row(_spotify.Ada)!.RefreshToken);
    }

    [Fact]
    public async Task AC2_deletes_the_tokens_and_asks_to_sign_in_again_on_invalid_grant()
    {
        var bob = Guid.CreateVersion7();
        _spotify.Tokens.Put(bob, "BQD-bob", "AQD-bob");
        _spotify.Http.Answer(Expired(), InvalidGrant());

        var error = await Assert.ThrowsAsync<SpotifySignInRequiredException>(() => Get());

        Assert.Null(_spotify.Tokens.Row(_spotify.Ada));
        Assert.NotNull(_spotify.Tokens.Row(bob));
        Assert.Equal(2, _spotify.Http.Requests.Count);
        Assert.DoesNotContain("AQD", error.ToString());
    }

    [Theory]
    [InlineData(400, """{"error":"invalid_client"}""")]
    [InlineData(400, "not json")]
    [InlineData(400, """{"error":{"status":400}}""")]
    [InlineData(400, "[]")]
    [InlineData(401, """{"error":"invalid_grant"}""")]
    public async Task AC2_keeps_the_tokens_when_a_refresh_fails_for_another_reason(int status, string body)
    {
        _spotify.Http.Answer(Expired(), Json(body, (HttpStatusCode)status));

        var error = await Assert.ThrowsAsync<SpotifyException>(() => Get());

        Assert.Equal($"Spotify answered the token refresh with {status}", error.Message);
        Assert.NotNull(_spotify.Tokens.Row(_spotify.Ada));
    }

    [Theory]
    [InlineData("""{"expires_in":3600}""")]
    [InlineData("""{"access_token":"BQD-new"}""")]
    [InlineData("null")]
    [InlineData("<html>")]
    public async Task Keeps_the_tokens_when_the_refresh_answer_is_unusable(string body)
    {
        _spotify.Http.Answer(Expired(), Json(body));

        await Assert.ThrowsAsync<SpotifyException>(() => Get());

        Assert.Equal("AQD-old", _spotify.Tokens.Row(_spotify.Ada)!.RefreshToken);
    }

    [Fact]
    public async Task AC2_keeps_tokens_from_a_new_sign_in_that_lands_during_a_failing_refresh()
    {
        _spotify.Http.Respond = seen =>
        {
            if (seen.IsTokenRequest)
            {
                _spotify.Tokens.Put(_spotify.Ada, "BQD-signed-in", "AQD-signed-in");
                return InvalidGrant();
            }
            return seen.Bearer == "BQD-signed-in" ? Json("""{"name":"Song"}""") : Expired();
        };

        await Get();

        Assert.Equal("AQD-signed-in", _spotify.Tokens.Row(_spotify.Ada)!.RefreshToken);
    }

    [Fact]
    public async Task Never_stores_tokens_again_that_were_deleted_during_a_refresh()
    {
        _spotify.Http.Respond = seen =>
        {
            if (!seen.IsTokenRequest) return Expired();
            _spotify.Tokens.Remove(_spotify.Ada);
            return NewTokens();
        };

        await Assert.ThrowsAsync<SpotifySignInRequiredException>(() => Get());

        Assert.Null(_spotify.Tokens.Row(_spotify.Ada));
    }

    [Fact]
    public async Task AC2_asks_to_sign_in_again_when_no_tokens_are_stored()
    {
        _spotify.Tokens.Remove(_spotify.Ada);

        await Assert.ThrowsAsync<SpotifySignInRequiredException>(() => Get());

        Assert.Empty(_spotify.Http.Requests);
    }

    [Fact]
    public async Task Follows_an_absolute_link_on_the_web_api()
    {
        _spotify.Http.Answer(Json("""{"name":"Song"}"""));

        await Get("https://api.spotify.com/v1/me/tracks?offset=50&limit=50");

        Assert.Equal("https://api.spotify.com/v1/me/tracks?offset=50&limit=50", Assert.Single(_spotify.Http.Requests).Uri.ToString());
    }

    [Theory]
    [InlineData("https://evil.example/v1/me")]
    [InlineData("//evil.example/v1/me")]
    [InlineData("http://api.spotify.com/v1/me")]
    [InlineData("https://api.spotify.com:8443/v1/me")]
    [InlineData("https://api.spotify.com.evil.example/v1/me")]
    [InlineData("https://accounts.spotify.com/v1/me")]
    public async Task Never_sends_the_token_anywhere_but_the_web_api(string path)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Get(path));

        Assert.Empty(_spotify.Http.Requests);
        Assert.Equal(0, _spotify.Tokens.Reads);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(403)]
    [InlineData(404)]
    public async Task Reports_other_refusals_at_once(int status)
    {
        _spotify.Http.Answer(FakeSpotifyHttp.Status(status));

        var error = await Assert.ThrowsAsync<SpotifyException>(() => Get());

        Assert.Equal($"Spotify answered the Web API request with {status}", error.Message);
        Assert.Single(_spotify.Http.Requests);
    }

    [Theory]
    [InlineData("<html>")]
    [InlineData("null")]
    public async Task Reports_an_unreadable_answer(string body)
    {
        _spotify.Http.Answer(Json(body));

        await Assert.ThrowsAsync<SpotifyException>(() => Get());
    }

    [Fact]
    public async Task Reads_a_page_with_its_items_and_total()
    {
        _spotify.Http.Answer(Json("""{"items":[{"name":"A"},{"name":"B"}],"total":120,"next":"x"}"""));

        var page = await _spotify.Api().GetAsync<SpotifyPage<Track>>(_spotify.Ada, "v1/me/tracks", Cancel);

        Assert.Equal(120, page.Total);
        Assert.Equal([new("A"), new("B")], page.Items);
    }
}
