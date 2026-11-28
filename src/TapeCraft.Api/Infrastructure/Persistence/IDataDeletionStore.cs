namespace TapeCraft.Api.Infrastructure.Persistence;

/// <summary>Erases what tape-craft keeps about a listener.</summary>
public interface IDataDeletionStore
{
    /// <summary>
    /// Deletes the listener and every record that belongs to them, all or nothing.
    /// Deleting a listener who is already gone succeeds.
    /// </summary>
    Task DeleteAllAsync(Guid listenerId, CancellationToken cancellationToken);
}
