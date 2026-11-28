namespace TapeCraft.Api.Infrastructure.Persistence;

/// <summary>Tells whether a session still belongs to someone.</summary>
public interface IListenerLookup
{
    Task<bool> ExistsAsync(Guid listenerId, CancellationToken cancellationToken);
}
