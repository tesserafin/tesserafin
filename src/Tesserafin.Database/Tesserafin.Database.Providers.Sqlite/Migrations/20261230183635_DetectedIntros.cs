using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tesserafin.Database.Providers.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class DetectedIntros : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // They came from extensions, which no longer exist, and nothing says how sure they are.
            migrationBuilder.Sql("DELETE FROM \"MediaSegments\";");

            migrationBuilder.DropColumn(
                name: "SegmentProviderId",
                table: "MediaSegments");

            migrationBuilder.AddColumn<int>(
                name: "Origin",
                table: "MediaSegments",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Origin",
                table: "MediaSegments");

            migrationBuilder.AddColumn<string>(
                name: "SegmentProviderId",
                table: "MediaSegments",
                type: "TEXT",
                nullable: false,
                defaultValue: string.Empty);
        }
    }
}
