using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tesserafin.Database.Providers.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class TrackPreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TrackPreferences",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    GroupId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IsSubtitle = table.Column<bool>(type: "INTEGER", nullable: false),
                    Language = table.Column<string>(type: "TEXT", nullable: true),
                    IsForced = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsHearingImpaired = table.Column<bool>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrackPreferences", x => new { x.UserId, x.GroupId, x.IsSubtitle });
                    table.ForeignKey(
                        name: "FK_TrackPreferences_BaseItems_GroupId",
                        column: x => x.GroupId,
                        principalTable: "BaseItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TrackPreferences_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TrackPreferences_GroupId",
                table: "TrackPreferences",
                column: "GroupId");

            migrationBuilder.Sql(
                """
                INSERT INTO TrackPreferences (UserId, GroupId, IsSubtitle, Language, IsForced, IsHearingImpaired, Title)
                SELECT UserId, SeriesId, IsSubtitle, Language, IsForced, IsHearingImpaired, Title FROM SeriesTrackPreferences;
                """);

            migrationBuilder.DropTable(
                name: "SeriesTrackPreferences");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SeriesTrackPreferences",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SeriesId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IsSubtitle = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsForced = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsHearingImpaired = table.Column<bool>(type: "INTEGER", nullable: false),
                    Language = table.Column<string>(type: "TEXT", nullable: true),
                    Title = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeriesTrackPreferences", x => new { x.UserId, x.SeriesId, x.IsSubtitle });
                    table.ForeignKey(
                        name: "FK_SeriesTrackPreferences_BaseItems_SeriesId",
                        column: x => x.SeriesId,
                        principalTable: "BaseItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SeriesTrackPreferences_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SeriesTrackPreferences_SeriesId",
                table: "SeriesTrackPreferences",
                column: "SeriesId");

            migrationBuilder.Sql(
                """
                INSERT INTO SeriesTrackPreferences (UserId, SeriesId, IsSubtitle, Language, IsForced, IsHearingImpaired, Title)
                SELECT UserId, GroupId, IsSubtitle, Language, IsForced, IsHearingImpaired, Title FROM TrackPreferences;
                """);

            migrationBuilder.DropTable(
                name: "TrackPreferences");
        }
    }
}
