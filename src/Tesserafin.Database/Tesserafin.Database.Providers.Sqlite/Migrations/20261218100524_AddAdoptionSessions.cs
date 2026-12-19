using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tesserafin.Database.Providers.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddAdoptionSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AdoptionSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    Failure = table.Column<int>(type: "INTEGER", nullable: true),
                    SourceUrl = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: false),
                    SourceServerId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    SourceServerName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    SourceVersion = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    ItemCount = table.Column<int>(type: "INTEGER", nullable: false),
                    Summary = table.Column<string>(type: "TEXT", nullable: true),
                    Capture = table.Column<byte[]>(type: "BLOB", nullable: true),
                    Mapping = table.Column<string>(type: "TEXT", nullable: true),
                    Plan = table.Column<byte[]>(type: "BLOB", nullable: true),
                    PlanSummary = table.Column<string>(type: "TEXT", nullable: true),
                    PlanSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdoptionSessions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdoptionSessions_CreatedAt",
                table: "AdoptionSessions",
                column: "CreatedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdoptionSessions");
        }
    }
}
