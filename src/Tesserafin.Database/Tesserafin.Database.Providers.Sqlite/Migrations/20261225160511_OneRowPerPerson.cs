using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tesserafin.Database.Providers.Sqlite.Migrations
{
    /// <summary>
    /// Tells people apart by their name without case, accents and punctuation, and merges the ones that were
    /// stored several times. An item credits a person once for each type, and its credits are stored together.
    /// </summary>
    public partial class OneRowPerPerson : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The clean name comes from the item of the same person, because SQLite only lowers the case of
            // plain letters. A person without an item gets the right one when a film is next refreshed.
            migrationBuilder.Sql(
                """
                CREATE TEMP TABLE "KeptPeople" AS
                SELECT "Id", "Name", "CleanName", "PersonType", first_value("Id") OVER (PARTITION BY "CleanName", "PersonType" ORDER BY "Id") AS "KeptId"
                FROM (
                    SELECT "p"."Id", "p"."Name", COALESCE("p"."PersonType", 'Unknown') AS "PersonType", COALESCE((
                        SELECT "b"."CleanName" FROM "BaseItems" AS "b"
                        WHERE "b"."Name" = "p"."Name" AND "b"."Type" = 'Tesserafin.Controller.Entities.Person' AND "b"."CleanName" <> ''), lower("p"."Name")) AS "CleanName"
                    FROM "Peoples" AS "p"
                );
                CREATE UNIQUE INDEX "temp"."IX_KeptPeople_Id" ON "KeptPeople" ("Id");

                CREATE TABLE "NewPeoples" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_Peoples" PRIMARY KEY,
                    "CleanName" TEXT NOT NULL,
                    "Name" TEXT NOT NULL,
                    "PersonType" TEXT NOT NULL
                ) WITHOUT ROWID;
                INSERT INTO "NewPeoples" ("Id", "CleanName", "Name", "PersonType")
                SELECT "Id", "CleanName", "Name", "PersonType" FROM "KeptPeople" WHERE "Id" = "KeptId";

                CREATE TABLE "NewPeopleBaseItemMap" (
                    "ItemId" TEXT NOT NULL,
                    "PeopleId" TEXT NOT NULL,
                    "ListOrder" INTEGER NOT NULL,
                    "Role" TEXT NULL,
                    "SortOrder" INTEGER NULL,
                    CONSTRAINT "PK_PeopleBaseItemMap" PRIMARY KEY ("ItemId", "PeopleId"),
                    CONSTRAINT "FK_PeopleBaseItemMap_BaseItems_ItemId" FOREIGN KEY ("ItemId") REFERENCES "BaseItems" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_PeopleBaseItemMap_Peoples_PeopleId" FOREIGN KEY ("PeopleId") REFERENCES "NewPeoples" ("Id") ON DELETE CASCADE
                ) WITHOUT ROWID;
                INSERT INTO "NewPeopleBaseItemMap" ("ItemId", "PeopleId", "ListOrder", "Role", "SortOrder")
                SELECT "ItemId", "KeptId", "ListOrder", "Role", "SortOrder"
                FROM (
                    SELECT "m"."ItemId", "k"."KeptId", COALESCE("m"."ListOrder", 0) AS "ListOrder", "m"."Role", "m"."SortOrder",
                        row_number() OVER (PARTITION BY "m"."ItemId", "k"."KeptId" ORDER BY "m"."ListOrder") AS "Rank"
                    FROM "PeopleBaseItemMap" AS "m"
                    INNER JOIN "KeptPeople" AS "k" ON "k"."Id" = "m"."PeopleId"
                )
                WHERE "Rank" = 1;

                DROP TABLE "PeopleBaseItemMap";
                DROP TABLE "Peoples";
                DROP TABLE "KeptPeople";
                ALTER TABLE "NewPeoples" RENAME TO "Peoples";
                ALTER TABLE "NewPeopleBaseItemMap" RENAME TO "PeopleBaseItemMap";
                CREATE UNIQUE INDEX "IX_Peoples_CleanName_PersonType" ON "Peoples" ("CleanName", "PersonType");
                CREATE INDEX "IX_PeopleBaseItemMap_PeopleId" ON "PeopleBaseItemMap" ("PeopleId");
                """);
        }
    }
}
