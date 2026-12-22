using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TapeCraft.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLibrarySyncChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "ck_tracks_duration_ms",
                table: "tracks",
                sql: "duration_ms >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_library_sync_items_details",
                table: "library_sync_items",
                sql: "num_nulls(name, duration_ms, artist_names, album_name) IN (0, 4)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_library_sync_items_duration_ms",
                table: "library_sync_items",
                sql: "duration_ms >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_tracks_duration_ms",
                table: "tracks");

            migrationBuilder.DropCheckConstraint(
                name: "ck_library_sync_items_details",
                table: "library_sync_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_library_sync_items_duration_ms",
                table: "library_sync_items");
        }
    }
}
