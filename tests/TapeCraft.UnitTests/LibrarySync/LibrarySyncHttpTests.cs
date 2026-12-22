using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using TapeCraft.UnitTests.Web;

namespace TapeCraft.UnitTests.LibrarySync;

public sealed class LibrarySyncHttpTests : IAsyncLifetime
{
    private const string Path = "/api/library/sync";
    private static readonly Guid Nothing = Guid.Empty;

    private readonly AppFactory _app = new();
    private HttpClient _browser = null!;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _browser = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var start = await _browser.GetAsync("/auth/spotify/sign-in", Cancel);
        var state = QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"].ToString();
        await _browser.GetAsync($"/auth/spotify/callback?code=the-code&state={state}", Cancel);
    }

    public async ValueTask DisposeAsync()
    {
        _browser.Dispose();
        await _app.DisposeAsync();
    }

    private static string Body(string action, Guid revision) => JsonSerializer.Serialize(new { action, revision });

    private async Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response)> Post(
        string body, string type = "application/json", params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Path) { Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue(type)) };
        foreach (var (name, value) in headers) request.Headers.Add(name, value);

        var response = await _browser.SendAsync(request, Cancel);
        var text = await response.Content.ReadAsStringAsync(Cancel);

        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement, response);
    }

    [Fact]
    public async Task Syncs_page_by_page_from_the_revision_of_the_last_answer()
    {
        var idle = JsonDocument.Parse(await _browser.GetStringAsync(Path, Cancel)).RootElement;
        Assert.Equal("""{"phase":"idle","stored":0,"total":null,"revision":"00000000-0000-0000-0000-000000000000"}""", idle.ToString());
        Assert.Empty(_app.Library.Offsets);

        var first = await Post(Body("start", Nothing));
        Assert.Equal(("partial", 50, 120), Read(first.Body));
        var second = await Post(Body("continue", first.Body.GetProperty("revision").GetGuid()));
        Assert.Equal(("partial", 100, 120), Read(second.Body));
        var third = await Post(Body("continue", second.Body.GetProperty("revision").GetGuid()));
        Assert.Equal(("complete", 120, 120), Read(third.Body));

        Assert.Equal([0, 50, 100], _app.Library.Offsets);
        Assert.Equal("no-store", third.Response.Headers.CacheControl?.ToString());

        static (string?, int, int) Read(JsonElement status) =>
            (status.GetProperty("phase").GetString(), status.GetProperty("stored").GetInt32(), status.GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData("""{"action":"stop","revision":"b25a300e-29ab-4cfd-a591-693a1c2aefe9"}""", "action", "Action must be start or continue.")]
    [InlineData("""{"revision":"b25a300e-29ab-4cfd-a591-693a1c2aefe9"}""", "action", "Action is required.")]
    [InlineData("""{"action":"start"}""", "revision", "Revision is required.")]
    [InlineData("""{"action":"start","revision":"x"}""", "revision", "This field is unknown or its value has the wrong type.")]
    [InlineData("""{"action":"start","revision":"b25a300e-29ab-4cfd-a591-693a1c2aefe9","user":1}""", "user", "This field is unknown or its value has the wrong type.")]
    [InlineData("{", "body", "The body must be a JSON object.")]
    [InlineData("", "body", "The body must be a JSON object.")]
    [InlineData("null", "body", "The body must be a JSON object.")]
    [InlineData("[]", "body", "The body must be a JSON object.")]
    public async Task An_invalid_request_is_refused_with_the_field_at_fault(string body, string field, string message)
    {
        var answer = await Post(body);

        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Equal("application/problem+json", answer.Response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("invalid_request", answer.Body.GetProperty("code").GetString());
        var error = Assert.Single(answer.Body.GetProperty("errors").EnumerateObject());
        Assert.Equal((field, message), (error.Name, error.Value[0].GetString()));
        Assert.Empty(_app.Library.Offsets);
    }

    [Fact]
    public async Task Only_JSON_is_read()
    {
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await Post(Body("start", Nothing), "text/plain")).Status);
        Assert.Empty(_app.Library.Offsets);
    }

    [Fact]
    public async Task Without_a_session_nothing_is_shown_or_read()
    {
        using var stranger = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync(Path, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsync(Path, new StringContent(Body("start", Nothing), Encoding.UTF8, "application/json"), Cancel)).StatusCode);
        Assert.Empty(_app.Library.Offsets);
    }
}
