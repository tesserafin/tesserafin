using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tesserafin.Database.Providers.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class DropUserSyncPlayAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SyncPlayAccess",
                table: "Users");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SyncPlayAccess",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }
    }
}
