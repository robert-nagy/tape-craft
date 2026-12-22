using TapeCraft.Api.Infrastructure.Spotify;

namespace TapeCraft.Api.Web;

public static class SpotifyFailure
{
    public static IApplicationBuilder UseSpotifyFailure(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        try { await next(context); }
        catch (SpotifyRateLimitedException limit)
        {
            context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(limit.RetryAfter.TotalSeconds)).ToString();
            context.Response.StatusCode = 429;
        }
        catch (SpotifyException)
        {
            context.Response.StatusCode = 502;
        }
    });
}
