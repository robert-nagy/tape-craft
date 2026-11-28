using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TapeCraft.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDataOwners : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // No default owner: nothing wrote these tables yet, and a row in one of them fails the migration.
            migrationBuilder.AddColumn<Guid>(
                name: "user_id",
                table: "tracks",
                type: "uuid",
                nullable: false);

            migrationBuilder.AddColumn<Guid>(
                name: "user_id",
                table: "playlists",
                type: "uuid",
                nullable: false);

            migrationBuilder.AddColumn<Guid>(
                name: "user_id",
                table: "analysis",
                type: "uuid",
                nullable: false);

            migrationBuilder.CreateIndex(
                name: "ix_tracks_user_id",
                table: "tracks",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_playlists_user_id",
                table: "playlists",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_analysis_user_id",
                table: "analysis",
                column: "user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_analysis_users_user_id",
                table: "analysis",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_playlists_users_user_id",
                table: "playlists",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_tracks_users_user_id",
                table: "tracks",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_analysis_users_user_id",
                table: "analysis");

            migrationBuilder.DropForeignKey(
                name: "fk_playlists_users_user_id",
                table: "playlists");

            migrationBuilder.DropForeignKey(
                name: "fk_tracks_users_user_id",
                table: "tracks");

            migrationBuilder.DropIndex(
                name: "ix_tracks_user_id",
                table: "tracks");

            migrationBuilder.DropIndex(
                name: "ix_playlists_user_id",
                table: "playlists");

            migrationBuilder.DropIndex(
                name: "ix_analysis_user_id",
                table: "analysis");

            migrationBuilder.DropColumn(
                name: "user_id",
                table: "tracks");

            migrationBuilder.DropColumn(
                name: "user_id",
                table: "playlists");

            migrationBuilder.DropColumn(
                name: "user_id",
                table: "analysis");
        }
    }
}
