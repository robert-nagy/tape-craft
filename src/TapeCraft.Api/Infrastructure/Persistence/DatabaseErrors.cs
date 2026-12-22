using System.Data.Common;

namespace TapeCraft.Api.Infrastructure.Persistence;

public static class DatabaseErrors
{
    /// <summary>
    /// Whether trying again later can help, as when the server is down or restarting. EF Core wraps such errors,
    /// so the whole chain is searched.
    /// </summary>
    public static bool IsTemporary(Exception failure)
    {
        for (var error = failure; error is not null; error = error.InnerException)
            if (error is DbException { IsTransient: true }) return true;

        return false;
    }
}
