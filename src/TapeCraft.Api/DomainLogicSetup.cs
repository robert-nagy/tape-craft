using TapeCraft.DomainLogic.DeleteMyData;
using TapeCraft.DomainLogic.LibrarySongs;
using TapeCraft.DomainLogic.LibrarySync;
using TapeCraft.DomainLogic.SignIn;

namespace TapeCraft.Api;

public static class DomainLogicSetup
{
    /// <summary>The services the endpoints call. Persistence and Spotify register what these need.</summary>
    public static IServiceCollection AddDomainLogic(this IServiceCollection services)
    {
        services.AddScoped<SignInService>();
        services.AddScoped<DeleteMyDataService>();
        services.AddScoped<LibrarySyncService>();
        services.AddSingleton<SyncGate>();
        services.AddScoped<LibrarySongsService>();

        return services;
    }
}
