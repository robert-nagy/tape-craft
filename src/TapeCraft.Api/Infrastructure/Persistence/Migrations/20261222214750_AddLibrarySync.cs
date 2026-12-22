using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TapeCraft.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLibrarySync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DO $$ BEGIN IF EXISTS (SELECT 1 FROM tracks) THEN RAISE EXCEPTION 'Existing track rows need migration before library sync'; END IF; END $$;");
            migrationBuilder.DropIndex(
                name: "ix_tracks_user_id",
                table: "tracks");

            migrationBuilder.AddColumn<string>(
                name: "album_name",
                table: "tracks",
                type: "text",
                nullable: false);

            migrationBuilder.AddColumn<string[]>(
                name: "artist_names",
                table: "tracks",
                type: "text[]",
                nullable: false);

            migrationBuilder.AddColumn<int>(
                name: "duration_ms",
                table: "tracks",
                type: "integer",
                nullable: false);

            migrationBuilder.AddColumn<string>(
                name: "name",
                table: "tracks",
                type: "text",
                nullable: false);

            migrationBuilder.AddColumn<string>(
                name: "spotify_track_id",
                table: "tracks",
                type: "text",
                nullable: false);

            migrationBuilder.CreateTable(
                name: "library_sync_items",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    spotify_track_id = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: true),
                    artist_names = table.Column<string[]>(type: "text[]", nullable: true),
                    album_name = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_library_sync_items", x => new { x.user_id, x.spotify_track_id });
                    table.ForeignKey(
                        name: "fk_library_sync_items_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "library_syncs",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    phase = table.Column<string>(type: "text", nullable: false),
                    revision = table.Column<Guid>(type: "uuid", nullable: false),
                    next_offset = table.Column<int>(type: "integer", nullable: false),
                    total = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_library_syncs", x => x.user_id);
                    table.ForeignKey(
                        name: "fk_library_syncs_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_tracks_user_id_spotify_track_id",
                table: "tracks",
                columns: new[] { "user_id", "spotify_track_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "library_sync_items");

            migrationBuilder.DropTable(
                name: "library_syncs");

            migrationBuilder.DropIndex(
                name: "ix_tracks_user_id_spotify_track_id",
                table: "tracks");

            migrationBuilder.DropColumn(
                name: "album_name",
                table: "tracks");

            migrationBuilder.DropColumn(
                name: "artist_names",
                table: "tracks");

            migrationBuilder.DropColumn(
                name: "duration_ms",
                table: "tracks");

            migrationBuilder.DropColumn(
                name: "name",
                table: "tracks");

            migrationBuilder.DropColumn(
                name: "spotify_track_id",
                table: "tracks");

            migrationBuilder.CreateIndex(
                name: "ix_tracks_user_id",
                table: "tracks",
                column: "user_id");
        }
    }
}
