using Microsoft.EntityFrameworkCore;

namespace TapeCraft.Api.Infrastructure.Persistence;

public sealed class EfListenerLookup(TapeCraftDbContext db) : IListenerLookup
{
    public Task<bool> ExistsAsync(Guid listenerId, CancellationToken cancellationToken) =>
        db.Users.AnyAsync(u => u.Id == listenerId, cancellationToken);
}
