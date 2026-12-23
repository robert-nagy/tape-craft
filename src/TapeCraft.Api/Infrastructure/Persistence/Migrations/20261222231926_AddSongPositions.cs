using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TapeCraft.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSongPositions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Pages saved by an unfinished sync have no order, so they go. A listener who already has a library
            // is back to that library; the others start their sync again.
            migrationBuilder.Sql("""
                UPDATE library_syncs SET phase = 'complete', next_offset = library.songs, total = library.songs, revision = gen_random_uuid()
                FROM (SELECT user_id, count(*) AS songs FROM tracks GROUP BY user_id) library
                WHERE library.user_id = library_syncs.user_id AND library_syncs.phase <> 'complete';
                DELETE FROM library_syncs WHERE phase <> 'complete';
                DELETE FROM library_sync_items;
                """);

            migrationBuilder.AddColumn<int>(
                name: "position",
                table: "tracks",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "position",
                table: "library_sync_items",
                type: "integer",
                nullable: false);

            migrationBuilder.CreateIndex(
                name: "ix_tracks_user_id_position",
                table: "tracks",
                columns: new[] { "user_id", "position" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_tracks_position",
                table: "tracks",
                sql: "position >= 0");

            migrationBuilder.CreateIndex(
                name: "ix_library_sync_items_user_id_position",
                table: "library_sync_items",
                columns: new[] { "user_id", "position" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_library_sync_items_position",
                table: "library_sync_items",
                sql: "position >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_tracks_user_id_position",
                table: "tracks");

            migrationBuilder.DropCheckConstraint(
                name: "ck_tracks_position",
                table: "tracks");

            migrationBuilder.DropIndex(
                name: "ix_library_sync_items_user_id_position",
                table: "library_sync_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_library_sync_items_position",
                table: "library_sync_items");

            migrationBuilder.DropColumn(
                name: "position",
                table: "tracks");

            migrationBuilder.DropColumn(
                name: "position",
                table: "library_sync_items");
        }
    }
}
