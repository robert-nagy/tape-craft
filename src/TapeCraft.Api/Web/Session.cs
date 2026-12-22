using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using TapeCraft.Api.Infrastructure.Persistence;

namespace TapeCraft.Api.Web;

/// <summary>The Data Protection key ring and the listener's session cookie.</summary>
public static class Session
{
    public const string CookieName = "tapecraft.session";
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);

    /// <summary>The routes that see the session; every route for signed-in listeners belongs under it.</summary>
    public const string ApiPath = "/api";

    /// <summary>
    /// Keeps the key ring in DATA_PROTECTION_KEYS_DIR, outside the container (ADR 0001), so that a redeploy
    /// neither signs listeners out nor makes their stored tokens unreadable.
    /// </summary>
    public static IServiceCollection AddDataProtectionKeys(this IServiceCollection services)
    {
        services.AddDataProtection().SetApplicationName("tape-craft");
        services.AddOptions<KeyManagementOptions>().Configure<SignInConfig, ILoggerFactory>((options, config, logs) =>
            options.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(config.DataProtectionKeysDirectory), logs));
        return services;
    }

    public static IServiceCollection AddSessionCookie(this IServiceCollection services)
    {
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.Cookie.Name = CookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.Path = "/";
            options.ExpireTimeSpan = Lifetime;
            options.SlidingExpiration = true;
            options.Events.OnValidatePrincipal = RejectUnknownListener;
            // The handler plans a renewal before it validates, so outside the API, where nothing is checked,
            // it has to be told not to.
            options.Events.OnCheckSlidingExpiration = context =>
            {
                if (!IsApi(context.Request)) context.ShouldRenew = false;
                return Task.CompletedTask;
            };
            // An API caller without a session gets a status code, not a redirect to a login page.
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });
        services.AddAuthorization();
        return services;
    }

    private static bool IsApi(HttpRequest request) => request.Path.StartsWithSegments(ApiPath);

    /// <summary>The signed-in listener's ID, or null when the session names none.</summary>
    public static Guid? ListenerId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    /// <summary>
    /// A session outlives its listener: another browser may hold a copy after "Delete my data". So each
    /// API request checks that the listener still exists. When that cannot be checked, the request fails
    /// and the session is kept.
    /// </summary>
    private static async Task RejectUnknownListener(CookieValidatePrincipalContext context)
    {
        // Only the API knows signed-in listeners. Elsewhere the request is anonymous and the cookie is left
        // alone, so that the health check and signing in never depend on this lookup.
        if (!IsApi(context.Request))
        {
            context.RejectPrincipal();
            return;
        }

        var listeners = context.HttpContext.RequestServices.GetRequiredService<IListenerLookup>();
        if (context.Principal?.ListenerId() is { } id && await listeners.ExistsAsync(id, context.HttpContext.RequestAborted)) return;
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(context.Scheme.Name);
    }
}
