using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using TapeCraft.Domain;

namespace TapeCraft.Api.Infrastructure.Persistence;

public sealed class TapeCraftDbContext(DbContextOptions<TapeCraftDbContext> options, IDataProtectionProvider protection)
    : DbContext(options)
{
    /// <summary>The Data Protection purpose for Spotify tokens at rest. Changing it makes stored tokens unreadable.</summary>
    public const string TokenPurpose = "TapeCraft.Tokens";

    /// <summary>Encrypts the tokens. Part of the model cache key, so that each key ring gets its own converters.</summary>
    internal IDataProtectionProvider Protection { get; } = protection;

    public DbSet<User> Users => Set<User>();
    public DbSet<Token> Tokens => Set<Token>();
    public DbSet<Track> Tracks => Set<Track>();
    public DbSet<SyncProgress> LibrarySyncs => Set<SyncProgress>();
    public DbSet<LibrarySyncItem> LibrarySyncItems => Set<LibrarySyncItem>();
    public DbSet<Analysis> Analysis => Set<Analysis>();
    public DbSet<Playlist> Playlists => Set<Playlist>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(user =>
        {
            user.Property(u => u.SpotifyUserId).IsRequired();
            user.HasIndex(u => u.SpotifyUserId).IsUnique();
        });

        // A listener's records go with them: "Delete my data" removes the user, and PostgreSQL the rest.
        modelBuilder.Entity<Track>().HasOne<User>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<Track>().HasIndex(t => new { t.UserId, t.SpotifyTrackId }).IsUnique();
        modelBuilder.Entity<Track>().Property(t => t.SpotifyTrackId).IsRequired();
        modelBuilder.Entity<Track>().Property(t => t.Name).IsRequired();
        modelBuilder.Entity<Track>().Property(t => t.ArtistNames).IsRequired();
        modelBuilder.Entity<Track>().Property(t => t.AlbumName).IsRequired();
        // Not unique: a sync moves many songs at once, and they would collide on the way.
        modelBuilder.Entity<Track>().HasIndex(t => new { t.UserId, t.Position });
        modelBuilder.Entity<Track>().ToTable(table =>
        {
            table.HasCheckConstraint("ck_tracks_duration_ms", "duration_ms >= 0");
            table.HasCheckConstraint("ck_tracks_position", "position >= 0");
        });
        modelBuilder.Entity<SyncProgress>().HasKey(s => s.UserId);
        modelBuilder.Entity<SyncProgress>().HasOne<User>().WithOne().HasForeignKey<SyncProgress>(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        // Stored as partial, restartRequired or complete.
        modelBuilder.Entity<SyncProgress>().Property(s => s.Phase).HasConversion(
            phase => JsonNamingPolicy.CamelCase.ConvertName(phase.ToString()), stored => Enum.Parse<SyncPhase>(stored, true));
        modelBuilder.Entity<LibrarySyncItem>().HasKey(i => new { i.UserId, i.SpotifyTrackId });
        modelBuilder.Entity<LibrarySyncItem>().HasIndex(i => new { i.UserId, i.Position });
        modelBuilder.Entity<LibrarySyncItem>().ToTable(table =>
        {
            // All of a song's details or none: a song the library already has is staged by its ID alone.
            table.HasCheckConstraint("ck_library_sync_items_details", "num_nulls(name, duration_ms, artist_names, album_name) IN (0, 4)");
            table.HasCheckConstraint("ck_library_sync_items_duration_ms", "duration_ms >= 0");
            table.HasCheckConstraint("ck_library_sync_items_position", "position >= 0");
        });
        modelBuilder.Entity<LibrarySyncItem>().HasOne<User>().WithMany().HasForeignKey(i => i.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<Analysis>().HasOne<User>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<Playlist>().HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);

        // Encrypted on write and decrypted on read, so neither token is ever stored in clear text.
        var protector = Protection.CreateProtector(TokenPurpose);
        var encrypted = new ValueConverter<string, string>(plain => protector.Protect(plain), stored => protector.Unprotect(stored));
        modelBuilder.Entity<Token>(token =>
        {
            token.Property(t => t.AccessToken).HasConversion(encrypted).IsRequired();
            token.Property(t => t.RefreshToken).HasConversion(encrypted).IsRequired();
            token.HasOne<User>().WithOne().HasForeignKey<Token>(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>
/// EF Core builds the model once per cache key. The default key is the context type, which would keep the
/// converters, and so the key ring, of the first context built in the process.
/// </summary>
internal sealed class ProtectionModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) =>
        context is TapeCraftDbContext tapeCraft ? (context.GetType(), tapeCraft.Protection, designTime) : (context.GetType(), designTime);
}
