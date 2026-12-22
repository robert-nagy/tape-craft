using TapeCraft.Api.Infrastructure.Spotify;

namespace TapeCraft.Api.Web;

public static class SpotifyFailure
{
    /// <summary>Answers for a request that Spotify limited, refused or never answered.</summary>
    public static IApplicationBuilder UseSpotifyFailure(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        try
        {
            await next(context);
        }
        catch (SpotifyRateLimitedException limit) when (!context.Response.HasStarted)
        {
            context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(limit.RetryAfter.TotalSeconds)).ToString();
            await Problems.Create(StatusCodes.Status429TooManyRequests, "spotify_rate_limited", "Spotify is limiting requests.").ExecuteAsync(context);
        }
        catch (SpotifyException failure) when (!context.Response.HasStarted)
        {
            // The message names the step and the status, never a code or token.
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SpotifyFailure))
                .LogWarning("A request to Spotify failed: {Message} ({Cause})", failure.Message, failure.GetBaseException().GetType().Name);
            await Problems.Create(StatusCodes.Status502BadGateway, "spotify_failed", "Spotify could not answer.").ExecuteAsync(context);
        }
    });
}
