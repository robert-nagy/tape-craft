using Microsoft.EntityFrameworkCore;
using TapeCraft.DomainLogic.DeleteMyData;

namespace TapeCraft.Api.Infrastructure.Persistence;

public sealed class EfDataDeletionStore(TapeCraftDbContext db) : IDataDeletionStore
{
    // Every table that holds a listener's records references users with ON DELETE CASCADE, which an
    // integration test checks. So this one statement, and with it one transaction, removes them all.
    public Task DeleteAllAsync(Guid listenerId, CancellationToken cancellationToken) =>
        db.Users.Where(u => u.Id == listenerId).ExecuteDeleteAsync(cancellationToken);
}
