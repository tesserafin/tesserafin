using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tesserafin.Database.Providers.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AccessTokenHashes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SQL cannot hash a token: the devices sign in again, and the keys are made again.
            migrationBuilder.Sql("DELETE FROM \"Devices\"; DELETE FROM \"ApiKeys\";");

            migrationBuilder.RenameColumn(
                name: "AccessToken",
                table: "Devices",
                newName: "AccessTokenHash");

            migrationBuilder.RenameIndex(
                name: "IX_Devices_AccessToken_DateLastActivity",
                table: "Devices",
                newName: "IX_Devices_AccessTokenHash_DateLastActivity");

            migrationBuilder.RenameColumn(
                name: "AccessToken",
                table: "ApiKeys",
                newName: "AccessTokenHash");

            migrationBuilder.RenameIndex(
                name: "IX_ApiKeys_AccessToken",
                table: "ApiKeys",
                newName: "IX_ApiKeys_AccessTokenHash");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // No token can be found again from its hash.
            migrationBuilder.Sql("DELETE FROM \"Devices\"; DELETE FROM \"ApiKeys\";");

            migrationBuilder.RenameColumn(
                name: "AccessTokenHash",
                table: "Devices",
                newName: "AccessToken");

            migrationBuilder.RenameIndex(
                name: "IX_Devices_AccessTokenHash_DateLastActivity",
                table: "Devices",
                newName: "IX_Devices_AccessToken_DateLastActivity");

            migrationBuilder.RenameColumn(
                name: "AccessTokenHash",
                table: "ApiKeys",
                newName: "AccessToken");

            migrationBuilder.RenameIndex(
                name: "IX_ApiKeys_AccessTokenHash",
                table: "ApiKeys",
                newName: "IX_ApiKeys_AccessToken");
        }
    }
}
