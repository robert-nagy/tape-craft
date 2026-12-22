using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using TapeCraft.Api.Infrastructure.Persistence;
using TapeCraft.Api.Infrastructure.Spotify;
using TapeCraft.Api.Web;
using TapeCraft.Domain;

namespace TapeCraft.Api.Features.LibrarySyncFeature;

public static class LibrarySyncEndpoints
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Gates = new();
    private sealed record SavedPage(int? Total, SavedItem[]? Items);
    private sealed record SavedItem([property: JsonPropertyName("track")] SavedTrack? Track);
    private sealed record SavedTrack(string? Id, string? Name, [property: JsonPropertyName("duration_ms")] int DurationMs, SavedArtist[]? Artists, SavedAlbum? Album);
    private sealed record SavedArtist(string? Name);
    private sealed record SavedAlbum(string? Name);
    private sealed record SyncRequest(string Action, Guid Revision);

    public static IEndpointRouteBuilder MapLibrarySync(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/library/sync", Get).RequireAuthorization();
        endpoints.MapPost("/api/library/sync", Post).RequireAuthorization();
        return endpoints;
    }

    private static async Task<IResult> Get(HttpContext context, ILibrarySyncStore store)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (context.User.ListenerId() is not { } userId) return Results.Unauthorized();
        var sync = await store.GetAsync(userId, context.RequestAborted);
        return Results.Ok(Status(sync));
    }

    private static SyncStatus Status(SyncStatus? sync) => sync ?? new("idle", 0, null, Guid.Empty);

    private static async Task<IResult> Post(HttpContext context, ILibrarySyncStore store, ISpotifyWebApi spotify)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (context.User.ListenerId() is not { } userId) return Results.Unauthorized();
        if (context.Request.Headers.Origin.Count > 0 &&
            !string.Equals(context.Request.Headers.Origin, $"{context.Request.Scheme}://{context.Request.Host}", StringComparison.OrdinalIgnoreCase))
            return Results.Forbid();
        if (!context.Request.HasJsonContentType()) return Results.StatusCode(415);
        SyncRequest request;
        try
        {
            using var document = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2 ||
                !root.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("revision", out var revision) || revision.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(revision.GetString(), out var parsedRevision)) return Results.BadRequest();
            request = new SyncRequest(action.GetString()!, parsedRevision);
        }
        catch (JsonException) { return Results.BadRequest(); }
        if (request.Action is not ("start" or "continue")) return Results.BadRequest();
        var gate = Gates.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0)) return Results.Conflict();
        try
        {
            var current = await store.GetAsync(userId, context.RequestAborted);
            if (request.Revision != (current?.Revision ?? Guid.Empty) ||
                request.Action == "continue" && current?.Phase != "partial") return Results.Conflict();
            var offset = request.Action == "start" ? 0 : current!.Stored;
            SavedPage page;
            page = await spotify.GetAsync<SavedPage>(userId, $"v1/me/tracks?limit=50&offset={offset}", context.RequestAborted);
            if (page.Items is null) return Results.StatusCode(502);
            var songs = page.Items.Select(item => new LibrarySong(item.Track?.Id ?? "", item.Track?.Name ?? "",
                item.Track?.DurationMs ?? -1, item.Track?.Artists?.Select(a => a.Name ?? "").ToArray() ?? [],
                item.Track?.Album?.Name ?? "")).ToArray();
            ValidatedLibraryPage validated;
            try { validated = LibrarySyncRules.Validate(offset, page.Total ?? -1, songs, 50); }
            catch (ArgumentException) { return Results.StatusCode(502); }
            var result = await store.CommitAsync(userId, request.Action, request.Revision, offset, page.Total!.Value, songs, validated, context.RequestAborted);
            return result is null ? Results.Conflict() : Results.Ok(result);
        }
        finally { gate.Release(); }
    }
}
