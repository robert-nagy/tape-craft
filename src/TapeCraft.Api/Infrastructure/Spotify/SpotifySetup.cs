using TapeCraft.DomainLogic.LibrarySync;
using TapeCraft.DomainLogic.SignIn;

namespace TapeCraft.Api.Infrastructure.Spotify;

public static class SpotifySetup
{
    /// <summary>The longest one attempt may take; waits between attempts are not part of it.</summary>
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(10);

    public static IServiceCollection AddSpotify(this IServiceCollection services)
    {
        services.AddSingleton<SpotifySender>();
        services.AddSingleton<SpotifyRefreshLocks>();
        services.AddHttpClient<SpotifyClient>(http => http.Timeout = AttemptTimeout);
        services.AddTransient<ISpotify>(provider => provider.GetRequiredService<SpotifyClient>());
        services.AddTransient<SpotifyTokenRefresher>();
        services.AddHttpClient<ISpotifyWebApi, SpotifyWebApi>(http => http.Timeout = AttemptTimeout);
        services.AddTransient<ILikedSongsReader, SpotifyLikedSongsReader>();
        return services;
    }
}
