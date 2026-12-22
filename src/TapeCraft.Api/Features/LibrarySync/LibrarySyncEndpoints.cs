using Microsoft.AspNetCore.Mvc;
using TapeCraft.Api.Web;
using TapeCraft.Domain;
using TapeCraft.DomainLogic.LibrarySync;

namespace TapeCraft.Api.Features.LibrarySync;

/// <summary>Shows how far the sync of Liked Songs got, and syncs one more page.</summary>
public static class LibrarySyncEndpoints
{
    public const string Path = "/api/library/sync";

    public static IEndpointRouteBuilder MapLibrarySyncEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Path, GetStatus).RequireAuthorization();
        endpoints.MapPost(Path, SyncPage).RequireAuthorization().RequireSameOrigin();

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

        var outcome = await service.SyncPageAsync(listenerId, request.ToAction(), request.Revision!.Value, context.RequestAborted);

        return outcome.Result switch
        {
            SyncResult.Saved => Results.Ok(SyncStatusResponse.From(outcome.Progress!)),
            SyncResult.ListenerGone => Results.Unauthorized(),
            SyncResult.Busy => Problems.Create(
                StatusCodes.Status409Conflict, "sync_busy", "This library is already being synced."),
            SyncResult.OutOfDate => Problems.Create(
                StatusCodes.Status409Conflict, "sync_out_of_date", "The sync moved on since this page was loaded."),
            SyncResult.LibraryChanged => Problems.Create(
                StatusCodes.Status409Conflict, "library_changed", "The library changed during the sync. Start over."),
            SyncResult.PageUnusable => Problems.Create(
                StatusCodes.Status502BadGateway, "spotify_page_unusable", "Spotify sent an incomplete list of songs."),
            SyncResult.TrackUnsupported => Problems.Create(
                StatusCodes.Status502BadGateway, "track_unsupported", "The library holds a track that Spotify does not identify."),
            SyncResult.LibraryTooLarge => Problems.Create(
                StatusCodes.Status502BadGateway, "library_too_large", $"The library holds more than {SyncProgress.MaxSongs} songs."),
            _ => throw new InvalidOperationException($"No answer for {outcome.Result}"),
        };
    }
}
