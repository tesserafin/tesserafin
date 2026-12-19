using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tesserafin.Database.Providers.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddAdoptionJournal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AppliedAt",
                table: "AdoptionSessions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AppliedPlanSha256",
                table: "AdoptionSessions",
                type: "TEXT",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RolledBackAt",
                table: "AdoptionSessions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AdoptionCreatedAccounts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SessionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SourceUserId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RollbackOutcome = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdoptionCreatedAccounts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AdoptionCreatedAccounts_AdoptionSessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "AdoptionSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AdoptionJournal",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SessionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SourceUserId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    SourceItemId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Keys = table.Column<string>(type: "TEXT", nullable: true),
                    Before = table.Column<string>(type: "TEXT", nullable: true),
                    After = table.Column<string>(type: "TEXT", nullable: true),
                    Outcome = table.Column<int>(type: "INTEGER", nullable: false),
                    AppliedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    RollbackOutcome = table.Column<int>(type: "INTEGER", nullable: true),
                    RolledBackAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdoptionJournal", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AdoptionJournal_AdoptionSessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "AdoptionSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdoptionCreatedAccounts_SessionId_SourceUserId",
                table: "AdoptionCreatedAccounts",
                columns: new[] { "SessionId", "SourceUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AdoptionJournal_SessionId_SourceUserId_SourceItemId",
                table: "AdoptionJournal",
                columns: new[] { "SessionId", "SourceUserId", "SourceItemId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdoptionCreatedAccounts");

            migrationBuilder.DropTable(
                name: "AdoptionJournal");

            migrationBuilder.DropColumn(
                name: "AppliedAt",
                table: "AdoptionSessions");

            migrationBuilder.DropColumn(
                name: "AppliedPlanSha256",
                table: "AdoptionSessions");

            migrationBuilder.DropColumn(
                name: "RolledBackAt",
                table: "AdoptionSessions");
        }
    }
}
