using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using TapeCraft.Api.Infrastructure.Spotify;

namespace TapeCraft.Api.Web;

/// <summary>Asks the listener to sign in again when a request finds their Spotify tokens gone or refused.</summary>
public static class SpotifySignInRequired
{
    public const string Error = "spotify_sign_in_required";

    /// <summary>Ends the session and answers 401. Register it after authentication and before the endpoints.</summary>
    public static IApplicationBuilder UseSpotifySignInRequired(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (SpotifySignInRequiredException) when (!context.Response.HasStarted)
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.CacheControl = "no-store";
                await context.Response.WriteAsJsonAsync(new { error = Error, message = "Sign in with Spotify again." });
            }
        });
}
