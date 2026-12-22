namespace TapeCraft.Api.Web;

public static class Problems
{
    /// <summary>An error answer with a fixed text for people and a code for the page.</summary>
    public static IResult Create(int status, string code, string detail) =>
        Results.Problem(detail, statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = code });
}
