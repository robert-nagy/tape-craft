using TapeCraft.Domain;

namespace TapeCraft.Api.Infrastructure.Persistence;

public interface ILibrarySyncStore
{
    Task<SyncStatus?> GetAsync(Guid userId, CancellationToken cancellationToken);
    Task<SyncStatus?> CommitAsync(Guid userId, string action, Guid revision, int offset, int total,
        IReadOnlyList<LibrarySong> songs, ValidatedLibraryPage validated, CancellationToken cancellationToken);
}
