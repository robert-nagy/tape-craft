using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using TapeCraft.Api.Infrastructure.Persistence;
using TapeCraft.Api.Infrastructure.Spotify;
using TapeCraft.UnitTests.Web;
using static TapeCraft.UnitTests.SpotifyApi.FakeSpotifyHttp;

namespace TapeCraft.UnitTests.SpotifyApi;

/// <summary>
/// AC-2 through the real app. No route calls Spotify as the listener yet, so the test adds one behind the
/// app's own middleware.
/// </summary>
public sealed class SignInRequiredHttpTests
{
    private const string Path = "/api/test/spotify";

    private sealed class CallsSpotify(FakeTokenStore tokens) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Use(async (context, rest) =>
            {
                if (context.Request.Path != Path)
                {
                    await rest(context);
                    return;
                }

                var userId = Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
                tokens.Put(userId);
                var api = context.RequestServices.GetRequiredService<ISpotifyWebApi>();
                await context.Response.WriteAsJsonAsync(await api.GetAsync<JsonElement>(userId, "v1/me", context.RequestAborted));
            });
        };
    }

    [Fact]
    public async Task AC2_answers_401_and_ends_the_session_so_that_the_listener_signs_in_again()
    {
        var cancel = TestContext.Current.CancellationToken;
        var tokens = new FakeTokenStore();
        var spotify = new FakeSpotifyHttp { Respond = seen => seen.IsTokenRequest ? InvalidGrant() : Expired() };
        await using var factory = new AppFactory();
        await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ISpotifyTokenStore>(tokens);
            services.AddSingleton<IStartupFilter>(new CallsSpotify(tokens));
            services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => spotify));
        }));
        using var browser = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var start = await browser.GetAsync("/auth/spotify/sign-in", cancel);
        var state = QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"].ToString();
        await browser.GetAsync($"/auth/spotify/callback?code=c&state={state}", cancel);
        Assert.Contains("\"signedIn\":true", await browser.GetStringAsync("/api/session", cancel));

        var response = await browser.GetAsync(Path, cancel);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(
            """{"error":"spotify_sign_in_required","message":"Sign in with Spotify again."}""",
            await response.Content.ReadAsStringAsync(cancel));
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.True(response.Headers.Contains("Content-Security-Policy"));
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("tapecraft.session=;", StringComparison.Ordinal));
        Assert.Contains("\"signedIn\":false", await browser.GetStringAsync("/api/session", cancel));
        Assert.Equal(2, spotify.Requests.Count);
    }
}
