using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tesserafin.Database.Providers.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class SimplerUsers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // An account whose password was checked by a provider that is gone could not sign in. Without a password
            // of its own, it would now open to everyone: it is disabled (2) until an administrator gives it one.
            migrationBuilder.Sql(
                """
                UPDATE "Permissions" SET "Value" = 1 WHERE "Kind" = 2 AND "UserId" IN (
                    SELECT "Id" FROM "Users"
                    WHERE "AuthenticationProviderId" NOT LIKE '%.DefaultAuthenticationProvider' AND coalesce("Password", '') = '');
                """);

            // A list of blocked libraries (2) or channels (1) becomes a choice that holds none of them: nothing that was
            // hidden shows up, and an administrator chooses again. 16 and 15 give all of them, 5 and 4 hold the choice.
            migrationBuilder.Sql(
                """
                UPDATE "Permissions" SET "Value" = 0 WHERE
                    ("Kind" = 16 AND "UserId" IN (SELECT "UserId" FROM "Preferences" WHERE "Kind" = 2 AND "Value" <> ''))
                    OR ("Kind" = 15 AND "UserId" IN (SELECT "UserId" FROM "Preferences" WHERE "Kind" = 1 AND "Value" <> ''));
                UPDATE "Preferences" SET "Value" = '' WHERE
                    ("Kind" = 5 AND "UserId" IN (SELECT "UserId" FROM "Preferences" WHERE "Kind" = 2 AND "Value" <> ''))
                    OR ("Kind" = 4 AND "UserId" IN (SELECT "UserId" FROM "Preferences" WHERE "Kind" = 1 AND "Value" <> ''));
                DELETE FROM "Preferences" WHERE "Kind" IN (1, 2);
                DELETE FROM "Permissions" WHERE "Kind" IN (7, 8, 9, 12, 13, 17, 19, 20);
                """);

            migrationBuilder.DropColumn(
                name: "AuthenticationProviderId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "EnableUserPreferenceAccess",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "PasswordResetProviderId",
                table: "Users");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AuthenticationProviderId",
                table: "Users",
                type: "TEXT",
                maxLength: 255,
                nullable: false,
                defaultValue: string.Empty);

            migrationBuilder.AddColumn<bool>(
                name: "EnableUserPreferenceAccess",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PasswordResetProviderId",
                table: "Users",
                type: "TEXT",
                maxLength: 255,
                nullable: false,
                defaultValue: string.Empty);
        }
    }
}
