namespace TapeCraft.Api.Web;

/// <summary>
/// Refuses requests that another site's page sent. The session cookie is SameSite=Lax and CORS is off, so this
/// is a second line of defence.
/// </summary>
public static class SameOrigin
{
    public static TBuilder RequireSameOrigin<TBuilder>(this TBuilder endpoint) where TBuilder : IEndpointConventionBuilder =>
        endpoint.AddEndpointFilter(async (context, next) =>
        {
            var config = context.HttpContext.RequestServices.GetRequiredService<SignInConfig>();
            if (IsOwnPage(context.HttpContext.Request.Headers, config)) return await next(context);

            return Problems.Create(StatusCodes.Status403Forbidden, "foreign_origin", "Only TapeCraft's own page can do this.");
        });

    private static bool IsOwnPage(IHeaderDictionary headers, SignInConfig config)
    {
        // The browser compares the addresses itself, so a proxy that ends TLS or renames the host does not matter.
        var site = headers["Sec-Fetch-Site"].ToString();
        if (site.Length > 0) return site is "same-origin" or "none";

        // Older browsers. The app may see another scheme and host than they do, so it compares with its public address.
        var origin = headers.Origin.ToString();
        return origin.Length == 0 || string.Equals(origin, config.RedirectUri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);
    }
}
