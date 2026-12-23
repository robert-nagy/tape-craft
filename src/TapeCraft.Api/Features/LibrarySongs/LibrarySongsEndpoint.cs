using TapeCraft.Api.Web;
using TapeCraft.DomainLogic.LibrarySongs;

namespace TapeCraft.Api.Features.LibrarySongs;

/// <summary>Lists the signed-in listener's saved songs, one page at a time.</summary>
public static class LibrarySongsEndpoint
{
    public const string Path = "/api/library/songs";
    private const int MaxLimit = 50;

    public static IEndpointRouteBuilder MapLibrarySongsEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Path, GetPage).RequireAuthorization();

        return endpoints;
    }

    private static async Task<IResult> GetPage(
        HttpContext context, LibrarySongsService service,
        [WholeNumber(0, int.MaxValue, ErrorMessage = "Offset must be a whole number of at least 0.")] string? offset,
        [WholeNumber(1, MaxLimit, ErrorMessage = "Limit must be a whole number from 1 to 50.")] string? limit)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (context.User.ListenerId() is not { } listenerId) return Results.Unauthorized();

        var page = await service.GetPageAsync(
            listenerId, WholeNumberAttribute.Read(offset, 0), WholeNumberAttribute.Read(limit, MaxLimit), context.RequestAborted);

        return Results.Ok(LibrarySongsResponse.From(page));
    }
}
