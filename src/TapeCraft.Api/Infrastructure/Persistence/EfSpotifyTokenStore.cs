using Microsoft.EntityFrameworkCore;
using TapeCraft.Domain;

namespace TapeCraft.Api.Infrastructure.Persistence;

/// <summary>
/// Each operation uses its own <see cref="TapeCraftDbContext"/>, so that it reads what is stored now and never
/// saves a caller's unfinished changes.
/// </summary>
public sealed class EfSpotifyTokenStore(IServiceScopeFactory scopes) : ISpotifyTokenStore
{
    public async Task<Token?> FindAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TapeCraftDbContext>();
        return await db.Tokens.AsNoTracking().SingleOrDefaultAsync(t => t.UserId == userId, cancellationToken);
    }

    public Task<Token?> ReplaceAsync(Guid userId, string usedRefreshToken, SpotifyGrant grant, DateTimeOffset now, CancellationToken cancellationToken) =>
        ChangeAsync(userId, usedRefreshToken, (_, token) =>
        {
            token.Replace(grant, now);
            return token;
        }, cancellationToken);

    public Task<Token?> DeleteAsync(Guid userId, string usedRefreshToken, CancellationToken cancellationToken) =>
        ChangeAsync(userId, usedRefreshToken, (db, token) =>
        {
            db.Tokens.Remove(token);
            return null;
        }, cancellationToken);

    private async Task<Token?> ChangeAsync(
        Guid userId, string usedRefreshToken, Func<TapeCraftDbContext, Token, Token?> change, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TapeCraftDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // The row stays locked until the commit, so that a sign-in cannot replace it between the check and the write.
        // The tokens are encrypted differently each time, so the check cannot be part of the query.
        var rows = await db.Tokens.FromSql($"SELECT * FROM tokens WHERE user_id = {userId} FOR UPDATE").ToListAsync(cancellationToken);
        var token = rows.SingleOrDefault();
        if (token is null || token.RefreshToken != usedRefreshToken) return token;

        var result = change(db, token);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
