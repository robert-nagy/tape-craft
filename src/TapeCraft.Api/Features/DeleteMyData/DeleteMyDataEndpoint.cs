using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using TapeCraft.Api.Web;
using TapeCraft.DomainLogic.DeleteMyData;

namespace TapeCraft.Api.Features.DeleteMyData;

/// <summary>
/// "Delete my data": erase everything TapeCraft keeps about the signed-in listener and sign them out.
/// Playlists saved to their Spotify account are theirs and stay there, so nothing is sent to Spotify.
/// </summary>
public static class DeleteMyDataEndpoint
{
    public const string Path = "/api/my-data";

    public static IEndpointRouteBuilder MapDeleteMyDataEndpoint(this IEndpointRouteBuilder endpoints)
    {
        // Only DELETE: another site cannot send it with the session cookie (SameSite=Lax, and no CORS).
        endpoints.MapDelete(Path, Delete).RequireAuthorization();

        return endpoints;
    }

    private static async Task<IResult> Delete(HttpContext context, DeleteMyDataService service, ILoggerFactory logs)
    {
        if (context.User.ListenerId() is not { } listenerId) return Results.Unauthorized();

        try
        {
            await service.DeleteAsync(listenerId);
        }
        catch (Exception failure)
        {
            logs.CreateLogger(typeof(DeleteMyDataEndpoint)).LogError(failure, "Deleting a listener's data failed");
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }

        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        return Results.NoContent();
    }
}
