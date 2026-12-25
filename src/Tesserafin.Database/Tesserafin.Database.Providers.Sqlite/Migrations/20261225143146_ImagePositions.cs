using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tesserafin.Database.Providers.Sqlite.Migrations
{
    /// <summary>
    /// Identifies an image by its place among those of its item, instead of a random id that lost their order.
    /// The rows are stored in the order of that key, without a second copy of it.
    /// </summary>
    public partial class ImagePositions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE TABLE "NewBaseItemImageInfos" (
                    "ItemId" TEXT NOT NULL,
                    "Position" INTEGER NOT NULL,
                    "Blurhash" BLOB NULL,
                    "DateModified" TEXT NULL,
                    "Height" INTEGER NOT NULL,
                    "ImageType" INTEGER NOT NULL,
                    "Path" TEXT NOT NULL,
                    "Width" INTEGER NOT NULL,
                    CONSTRAINT "PK_BaseItemImageInfos" PRIMARY KEY ("ItemId", "Position"),
                    CONSTRAINT "FK_BaseItemImageInfos_BaseItems_ItemId" FOREIGN KEY ("ItemId") REFERENCES "BaseItems" ("Id") ON DELETE CASCADE
                ) WITHOUT ROWID;

                INSERT INTO "NewBaseItemImageInfos" ("ItemId", "Position", "Blurhash", "DateModified", "Height", "ImageType", "Path", "Width")
                SELECT "ItemId", row_number() OVER (PARTITION BY "ItemId" ORDER BY "rowid") - 1, "Blurhash", "DateModified", "Height", "ImageType", "Path", "Width"
                FROM "BaseItemImageInfos";

                DROP TABLE "BaseItemImageInfos";
                ALTER TABLE "NewBaseItemImageInfos" RENAME TO "BaseItemImageInfos";
                """);
        }
    }
}
