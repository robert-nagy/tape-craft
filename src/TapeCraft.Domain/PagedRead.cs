namespace TapeCraft.Domain;

/// <summary>
/// A bulk read of a Spotify collection that can stop and start again: each page is stored together with the
/// offset to continue from, so that a later read does not ask for what is already stored.
/// </summary>
public static class PagedRead
{
    /// <param name="startOffset">How far an earlier read got: the offset it last stored, or 0.</param>
    /// <param name="readPage">Reads the page that begins at the offset.</param>
    /// <param name="storePage">
    /// Keeps the items, as Spotify returned them, and the offset after them. Keep both in one transaction.
    /// </param>
    public static async Task FromAsync<T>(
        int startOffset,
        Func<int, CancellationToken, Task<SpotifyPage<T>>> readPage,
        Func<IReadOnlyList<T>, int, CancellationToken, Task> storePage,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(startOffset);
        var offset = startOffset;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await readPage(offset, cancellationToken);
            if (page.Items is null) throw new SpotifyException($"Spotify returned a page without items at {offset}");
            if (page.Items.Count == 0)
            {
                // Ending here with items left would pass off a partial read as a complete one.
                if (offset < page.Total) throw new SpotifyException($"Spotify returned an empty page at {offset} of {page.Total}");
                return;
            }
            offset += page.Items.Count;
            await storePage(page.Items, offset, cancellationToken);
            if (offset >= page.Total) return;
        }
    }
}
