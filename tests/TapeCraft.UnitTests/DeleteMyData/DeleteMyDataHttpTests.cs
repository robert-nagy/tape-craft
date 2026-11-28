using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using TapeCraft.UnitTests.Web;

namespace TapeCraft.UnitTests.DeleteMyData;

public sealed class DeleteMyDataHttpTests : IAsyncLifetime
{
    private const string Path = "/api/my-data";
    private const string SessionCookie = "tapecraft.session";

    private readonly AppFactory _app = new();
    private HttpClient _browser = null!;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _browser = NewBrowser();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _browser.Dispose();
        await _app.DisposeAsync();
    }

    private HttpClient NewBrowser(bool handleCookies = true) => _app.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = handleCookies,
    });

    /// <summary>Signs in through the real routes and returns the session cookie as "name=value".</summary>
    private async Task<string> SignIn()
    {
        var start = await _browser.GetAsync("/auth/spotify/sign-in", Cancel);
        var state = QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"].ToString();
        var callback = await _browser.GetAsync($"/auth/spotify/callback?code=the-code&state={state}", Cancel);
        var cookie = Assert.Single(Cookies(callback), c => c.Name == SessionCookie);
        return $"{cookie.Name}={cookie.Value}";
    }

    private CookieAuthenticationOptions SessionOptions => _app.Services
        .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CookieAuthenticationDefaults.AuthenticationScheme);

    /// <summary>A session cookie as the app writes it, signed in <paramref name="age"/> ago.</summary>
    private string ForgeSession(string listenerId, TimeSpan age = default)
    {
        var options = SessionOptions;
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, listenerId)], CookieAuthenticationDefaults.AuthenticationScheme);
        var issued = DateTimeOffset.UtcNow - age;
        var properties = new AuthenticationProperties { IssuedUtc = issued, ExpiresUtc = issued + options.ExpireTimeSpan };
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), properties, CookieAuthenticationDefaults.AuthenticationScheme);
        return $"{SessionCookie}={options.TicketDataFormat.Protect(ticket)}";
    }

    private static IList<SetCookieHeaderValue> Cookies(HttpResponseMessage response) =>
        response.Headers.TryGetValues(HeaderNames.SetCookie, out var values) ? SetCookieHeaderValue.ParseList(values.ToList()) : [];

    private static bool RemovesTheSession(HttpResponseMessage response) =>
        Cookies(response).Any(c => c.Name == SessionCookie && c.Expires < DateTimeOffset.UtcNow);

    private static bool TouchesTheSession(HttpResponseMessage response) => Cookies(response).Any(c => c.Name == SessionCookie);

    private Task<string> Session() => _browser.GetStringAsync("/api/session", Cancel);

    private static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string path, string cookie)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Cookie", cookie);
        return await client.SendAsync(request, Cancel);
    }

    [Fact]
    public async Task AC4_deletes_the_signed_in_listeners_data_and_signs_them_out()
    {
        await SignIn();
        var response = await _browser.DeleteAsync(Path, Cancel);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var deletion = Assert.Single(_app.Accounts.Deletions);
        Assert.Equal(_app.Store.LastUser!.Id, deletion.ListenerId);
        // A confirmed deletion finishes even when the browser goes away.
        Assert.False(deletion.Cancellable);
        Assert.True(RemovesTheSession(response), "the session cookie is not removed");
        Assert.Equal("""{"signedIn":false}""", await Session());
    }

    [Fact]
    public async Task AC5_keeps_the_listener_signed_in_when_the_deletion_fails()
    {
        await SignIn();
        _app.Accounts.DeletionFailure = new InvalidOperationException("secret database detail");
        var response = await _browser.DeleteAsync(Path, Cancel);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("secret", await response.Content.ReadAsStringAsync(Cancel));
        Assert.False(TouchesTheSession(response), "a failed deletion changed the session cookie");
        Assert.Contains("\"signedIn\":true", await Session());
    }

    [Fact]
    public async Task AC7_refuses_a_saved_copy_of_the_old_session_and_removes_it()
    {
        var old = await SignIn();
        await _browser.DeleteAsync(Path, Cancel);
        using var other = NewBrowser(handleCookies: false);

        var session = await Send(other, HttpMethod.Get, "/api/session", old);
        Assert.Equal("""{"signedIn":false}""", await session.Content.ReadAsStringAsync(Cancel));
        Assert.True(RemovesTheSession(session), "the old session cookie is not removed");

        var again = await Send(other, HttpMethod.Delete, Path, old);
        Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);
        Assert.Single(_app.Accounts.Deletions);
    }

    [Fact]
    public async Task AC7_signs_out_every_browser_of_a_listener_who_no_longer_exists()
    {
        await SignIn();
        Assert.Contains("\"signedIn\":true", await Session());
        _app.Accounts.Remove(_app.Store.LastUser!.Id);
        Assert.Equal("""{"signedIn":false}""", await Session());
    }

    [Fact]
    public async Task AC7_refuses_a_session_without_a_listener_id()
    {
        using var other = NewBrowser(handleCookies: false);

        var response = await Send(other, HttpMethod.Delete, Path, ForgeSession("not-an-id"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(RemovesTheSession(response));
        Assert.Empty(_app.Accounts.Deletions);
    }

    [Fact]
    public async Task A_session_that_cannot_be_checked_serves_nothing_and_is_kept()
    {
        await SignIn();
        _app.Accounts.LookupFailure = new InvalidOperationException("the database is down");
        // The test server hands an unhandled error to the caller; a real server answers 500.
        await Assert.ThrowsAsync<InvalidOperationException>(() => _browser.DeleteAsync(Path, Cancel));
        await Assert.ThrowsAsync<InvalidOperationException>(Session);
        Assert.Empty(_app.Accounts.Deletions);

        _app.Accounts.LookupFailure = null;
        Assert.Contains("\"signedIn\":true", await Session());
    }

    [Theory]
    [InlineData("/healthz", HttpStatusCode.OK)]
    [InlineData("/auth/spotify/sign-in", HttpStatusCode.Redirect)]
    [InlineData("/auth/spotify/callback?code=the-code&state=old", HttpStatusCode.Redirect)]
    [InlineData("/missing", HttpStatusCode.NotFound)]
    public async Task Routes_outside_the_api_ignore_the_session_and_never_check_it(string path, HttpStatusCode expected)
    {
        await SignIn();
        _app.Accounts.LookupFailure = new InvalidOperationException("the database is down");

        var response = await _browser.GetAsync(path, Cancel);

        Assert.Equal(expected, response.StatusCode);
        Assert.False(TouchesTheSession(response), "the session cookie changed");
        Assert.Equal(0, _app.Accounts.Lookups);
    }

    [Theory]
    [InlineData("/healthz")]
    [InlineData("/auth/spotify/sign-in")]
    [InlineData("/auth/spotify/callback?code=the-code&state=old")]
    [InlineData("/missing")]
    public async Task Routes_outside_the_api_never_renew_an_ageing_session(string path)
    {
        // Past half its lifetime, so that the cookie handler would renew it.
        var cookie = ForgeSession(Guid.CreateVersion7().ToString(), age: TimeSpan.FromDays(10));
        using var other = NewBrowser(handleCookies: false);

        var response = await Send(other, HttpMethod.Get, path, cookie);

        Assert.False(TouchesTheSession(response), "an unchecked session was renewed");
    }

    [Fact]
    public async Task The_api_renews_an_ageing_session_of_a_listener_who_still_exists()
    {
        var cookie = ForgeSession(Guid.CreateVersion7().ToString(), age: TimeSpan.FromDays(10));
        using var other = NewBrowser(handleCookies: false);

        var response = await Send(other, HttpMethod.Get, "/api/session", cookie);

        var renewed = Assert.Single(Cookies(response), c => c.Name == SessionCookie);
        var ticket = SessionOptions.TicketDataFormat.Unprotect(renewed.Value.ToString());
        Assert.True(ticket?.Properties.ExpiresUtc > DateTimeOffset.UtcNow.AddDays(13), "the session was not renewed");
    }

    [Fact]
    public async Task Signing_in_again_works_with_a_session_left_over_from_a_deleted_listener()
    {
        await SignIn();
        _app.Accounts.Remove(_app.Store.LastUser!.Id);
        await SignIn();
        Assert.Contains("\"signedIn\":true", await Session());
    }

    [Fact]
    public async Task Refuses_to_delete_without_a_session()
    {
        var response = await _browser.DeleteAsync(Path, Cancel);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_app.Accounts.Deletions);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task Deletes_only_on_DELETE(string method)
    {
        // A link or a form on another page can send only these two.
        var cookie = await SignIn();
        using var other = NewBrowser(handleCookies: false);
        var response = await Send(other, new HttpMethod(method), Path, cookie);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Empty(_app.Accounts.Deletions);
    }
}
