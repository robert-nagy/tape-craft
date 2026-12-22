using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using TapeCraft.DomainLogic.LibrarySync;

namespace TapeCraft.Api.Features.LibrarySync;

/// <summary>The body of <c>POST /api/library/sync</c>. Public, so that .NET's validation finds it.</summary>
/// <param name="Action">start or continue.</param>
/// <param name="Revision">The revision of the status the page shows.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SyncRequest(
    [property: Required(ErrorMessage = "Action is required.")]
    [property: AllowedValues(SyncRequest.Start, SyncRequest.Continue, null, ErrorMessage = "Action must be start or continue.")]
    string? Action,
    [property: Required(ErrorMessage = "Revision is required.")]
    Guid? Revision)
{
    private const string Start = "start";
    private const string Continue = "continue";

    /// <summary>The action to run. Call it on a validated request.</summary>
    public SyncAction ToAction() => Action == Start ? SyncAction.Start : SyncAction.Continue;
}
