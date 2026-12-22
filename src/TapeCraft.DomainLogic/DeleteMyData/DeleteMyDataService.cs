namespace TapeCraft.DomainLogic.DeleteMyData;

/// <summary>Erases everything TapeCraft keeps about a listener. Nothing is sent to Spotify.</summary>
public sealed class DeleteMyDataService(IDataDeletionStore store)
{
    /// <summary>
    /// Takes no cancellation token: a confirmed deletion finishes even when the browser goes away.
    /// </summary>
    public Task DeleteAsync(Guid listenerId) => store.DeleteAllAsync(listenerId, CancellationToken.None);
}
