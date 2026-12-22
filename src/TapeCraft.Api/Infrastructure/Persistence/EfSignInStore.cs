using Microsoft.EntityFrameworkCore;
using Npgsql;
using TapeCraft.Domain;
using TapeCraft.DomainLogic.SignIn;

namespace TapeCraft.Api.Infrastructure.Persistence;

public sealed class EfSignInStore(TapeCraftDbContext db) : ISignInStore
{
    public async Task<User> SaveSignInAsync(SpotifyProfile profile, SpotifyGrant grant, DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            return await SaveOnceAsync(profile, grant, now, cancellationToken);
        }
        catch (DbUpdateException failure) when (ARowWasDeleted(failure))
        {
            // A row was deleted after it was read, such as tokens Spotify refused to refresh. Start again from
            // what is stored now: the sign-in is newer than whatever removed it.
            db.ChangeTracker.Clear();
            return await SaveOnceAsync(profile, grant, now, cancellationToken);
        }
    }

    /// <summary>An update found its row gone, or new tokens found their listener gone.</summary>
    private static bool ARowWasDeleted(DbUpdateException failure) =>
        failure is DbUpdateConcurrencyException
        || failure.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };

    private async Task<User> SaveOnceAsync(SpotifyProfile profile, SpotifyGrant grant, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.SpotifyUserId == profile.Id, cancellationToken);
        if (user is null)
        {
            user = User.Register(profile, now);
            db.Users.Add(user);
        }
        else
        {
            user.UpdateProfile(profile);
        }

        var token = await db.Tokens.SingleOrDefaultAsync(t => t.UserId == user.Id, cancellationToken);
        if (token is null) db.Tokens.Add(Token.Issue(user.Id, grant, now));
        else token.Replace(grant, now);

        await db.SaveChangesAsync(cancellationToken);
        return user;
    }
}
