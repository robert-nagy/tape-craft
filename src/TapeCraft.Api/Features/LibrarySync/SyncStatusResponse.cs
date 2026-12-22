using System.Text.Json;
using TapeCraft.Domain;

namespace TapeCraft.Api.Features.LibrarySync;

/// <param name="Phase">idle, partial, restartRequired or complete.</param>
/// <param name="Stored">How many songs are saved.</param>
/// <param name="Total">How many songs the library holds; null until the first page is read.</param>
/// <param name="Revision">Sent back with the next request.</param>
public sealed record SyncStatusResponse(string Phase, int Stored, int? Total, Guid Revision)
{
    public static SyncStatusResponse From(SyncProgress progress) => new(
        JsonNamingPolicy.CamelCase.ConvertName(progress.Phase.ToString()), progress.NextOffset, progress.Total, progress.Revision);
}
