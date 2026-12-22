using TapeCraft.Api.Infrastructure.Persistence;

namespace TapeCraft.Api.Web;

public static class StorageFailure
{
    /// <summary>Answers 503 when the database cannot be reached. Other database errors stay errors of the app.</summary>
    public static IApplicationBuilder UseStorageFailure(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        try
        {
            await next(context);
        }
        catch (Exception failure) when (!context.Response.HasStarted && DatabaseErrors.IsTemporary(failure))
        {
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(StorageFailure))
                .LogError(failure, "The database cannot be reached");
            await Problems.Create(StatusCodes.Status503ServiceUnavailable, "storage_unavailable", "TapeCraft's storage is unavailable. Try again in a moment.")
                .ExecuteAsync(context);
        }
    });
}
