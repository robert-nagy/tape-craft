using Microsoft.AspNetCore.Mvc;
using TapeCraft.Api.Web;
using TapeCraft.DomainLogic.LibrarySync;

namespace TapeCraft.Api.Features.LibrarySync;

/// <summary>Shows how far the sync of Liked Songs got, and syncs one more page.</summary>
public static class LibrarySyncEndpoints
{
    public const string Path = "/api/library/sync";

    public static IEndpointRouteBuilder MapLibrarySyncEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Path, GetStatus).RequireAuthorization();
        endpoints.MapPost(Path, SyncPage).RequireAuthorization();

        return endpoints;
    }

    private static async Task<IResult> GetStatus(HttpContext context, LibrarySyncService service)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (context.User.ListenerId() is not { } listenerId) return Results.Unauthorized();

        var progress = await service.GetProgressAsync(listenerId, context.RequestAborted);

        return Results.Ok(SyncStatusResponse.From(progress));
    }

    private static async Task<IResult> SyncPage([FromBody] SyncRequest request, HttpContext context, LibrarySyncService service)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (context.User.ListenerId() is not { } listenerId) return Results.Unauthorized();
        if (context.Request.Headers.Origin.Count > 0 &&
            !string.Equals(context.Request.Headers.Origin, $"{context.Request.Scheme}://{context.Request.Host}", StringComparison.OrdinalIgnoreCase))
            return Results.Forbid();

        var outcome = await service.SyncPageAsync(listenerId, request.ToAction(), request.Revision!.Value, context.RequestAborted);

        return outcome switch
        {
            { Result: SyncResult.Saved, Progress: { } progress } => Results.Ok(SyncStatusResponse.From(progress)),
            { Result: SyncResult.PageUnusable } => Results.StatusCode(StatusCodes.Status502BadGateway),
            _ => Results.Conflict(),
        };
    }
}
