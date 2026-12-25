using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tesserafin.Database.Providers.Sqlite.Migrations
{
    /// <summary>
    /// Stores the link tables in the order of their key, without the second copy that SQLite keeps otherwise,
    /// and drops the indexes that no query needs. A missing channel, season or series is NULL.
    /// </summary>
    public partial class LighterTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var index in new[]
            {
                "IX_BaseItems_ExtraType_OwnerId",
                "IX_BaseItems_IsFolder_TopParentId_IsVirtualItem_PresentationUniqueKey_DateCreated",
                "IX_BaseItems_MediaType_TopParentId_IsVirtualItem_PresentationUniqueKey",
                "IX_BaseItems_Name",
                "IX_BaseItems_OwnerId",
                "IX_BaseItems_PresentationUniqueKey",
                "IX_BaseItems_SeasonId",
                "IX_BaseItems_SeriesName",
                "IX_BaseItems_TopParentId_Id",
                "IX_BaseItems_TopParentId_IsFolder_IsVirtualItem_DateCreated",
                "IX_BaseItems_TopParentId_MediaType_IsVirtualItem_DateCreated",
                "IX_BaseItems_TopParentId_Type_IsVirtualItem_DateCreated",
                "IX_BaseItems_Type_SeriesPresentationUniqueKey_IsFolder_IsVirtualItem",
                "IX_BaseItems_Type_SeriesPresentationUniqueKey_PresentationUniqueKey_SortName",
                "IX_BaseItems_Type_TopParentId_Id",
                "IX_BaseItems_Type_TopParentId_IsVirtualItem_PresentationUniqueKey_DateCreated",
                "IX_BaseItems_Type_TopParentId_StartDate",
            })
            {
                migrationBuilder.DropIndex(index, "BaseItems");
            }

            // Entity Framework cannot declare WITHOUT ROWID.
            migrationBuilder.Sql(
                """
                UPDATE "BaseItems" SET
                    "ChannelId" = NULLIF("ChannelId", '00000000-0000-0000-0000-000000000000'),
                    "SeasonId" = NULLIF("SeasonId", '00000000-0000-0000-0000-000000000000'),
                    "SeriesId" = NULLIF("SeriesId", '00000000-0000-0000-0000-000000000000')
                WHERE '00000000-0000-0000-0000-000000000000' IN ("ChannelId", "SeasonId", "SeriesId");
                CREATE INDEX "IX_BaseItems_OwnerId_ExtraType" ON "BaseItems" ("OwnerId", "ExtraType") WHERE "OwnerId" IS NOT NULL;
                CREATE INDEX "IX_BaseItems_Type_ChannelId_StartDate" ON "BaseItems" ("Type", "ChannelId", "StartDate") WHERE "ChannelId" IS NOT NULL;
                CREATE INDEX "IX_BaseItems_Type_TopParentId_StartDate" ON "BaseItems" ("Type", "TopParentId", "StartDate") WHERE "StartDate" IS NOT NULL;

                CREATE TABLE "NewAncestorIds" (
                    "ItemId" TEXT NOT NULL,
                    "ParentItemId" TEXT NOT NULL,
                    CONSTRAINT "PK_AncestorIds" PRIMARY KEY ("ItemId", "ParentItemId"),
                    CONSTRAINT "FK_AncestorIds_BaseItems_ItemId" FOREIGN KEY ("ItemId") REFERENCES "BaseItems" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_AncestorIds_BaseItems_ParentItemId" FOREIGN KEY ("ParentItemId") REFERENCES "BaseItems" ("Id") ON DELETE CASCADE
                ) WITHOUT ROWID;
                INSERT INTO "NewAncestorIds" ("ItemId", "ParentItemId")
                SELECT "ItemId", "ParentItemId" FROM "AncestorIds" ORDER BY "ItemId", "ParentItemId";
                DROP TABLE "AncestorIds";
                ALTER TABLE "NewAncestorIds" RENAME TO "AncestorIds";
                CREATE INDEX "IX_AncestorIds_ParentItemId" ON "AncestorIds" ("ParentItemId");

                CREATE TABLE "NewBaseItemProviders" (
                    "ItemId" TEXT NOT NULL,
                    "ProviderId" TEXT NOT NULL,
                    "ProviderValue" TEXT NOT NULL,
                    CONSTRAINT "PK_BaseItemProviders" PRIMARY KEY ("ItemId", "ProviderId"),
                    CONSTRAINT "FK_BaseItemProviders_BaseItems_ItemId" FOREIGN KEY ("ItemId") REFERENCES "BaseItems" ("Id") ON DELETE CASCADE
                ) WITHOUT ROWID;
                INSERT INTO "NewBaseItemProviders" ("ItemId", "ProviderId", "ProviderValue")
                SELECT "ItemId", "ProviderId", "ProviderValue" FROM "BaseItemProviders" ORDER BY "ItemId", "ProviderId";
                DROP TABLE "BaseItemProviders";
                ALTER TABLE "NewBaseItemProviders" RENAME TO "BaseItemProviders";
                CREATE INDEX "IX_BaseItemProviders_ProviderId_ProviderValue" ON "BaseItemProviders" ("ProviderId", "ProviderValue");

                CREATE TABLE "NewItemValuesMap" (
                    "ItemValueId" TEXT NOT NULL,
                    "ItemId" TEXT NOT NULL,
                    CONSTRAINT "PK_ItemValuesMap" PRIMARY KEY ("ItemValueId", "ItemId"),
                    CONSTRAINT "FK_ItemValuesMap_BaseItems_ItemId" FOREIGN KEY ("ItemId") REFERENCES "BaseItems" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_ItemValuesMap_ItemValues_ItemValueId" FOREIGN KEY ("ItemValueId") REFERENCES "ItemValues" ("ItemValueId") ON DELETE CASCADE
                ) WITHOUT ROWID;
                INSERT INTO "NewItemValuesMap" ("ItemValueId", "ItemId")
                SELECT "ItemValueId", "ItemId" FROM "ItemValuesMap" ORDER BY "ItemValueId", "ItemId";
                DROP TABLE "ItemValuesMap";
                ALTER TABLE "NewItemValuesMap" RENAME TO "ItemValuesMap";
                CREATE INDEX "IX_ItemValuesMap_ItemId" ON "ItemValuesMap" ("ItemId");

                CREATE TABLE "NewLinkedChildren" (
                    "ParentId" TEXT NOT NULL,
                    "ChildId" TEXT NOT NULL,
                    "ChildType" INTEGER NOT NULL,
                    "SortOrder" INTEGER NULL,
                    CONSTRAINT "PK_LinkedChildren" PRIMARY KEY ("ParentId", "ChildId"),
                    CONSTRAINT "FK_LinkedChildren_BaseItems_ChildId" FOREIGN KEY ("ChildId") REFERENCES "BaseItems" ("Id"),
                    CONSTRAINT "FK_LinkedChildren_BaseItems_ParentId" FOREIGN KEY ("ParentId") REFERENCES "BaseItems" ("Id")
                ) WITHOUT ROWID;
                INSERT INTO "NewLinkedChildren" ("ParentId", "ChildId", "ChildType", "SortOrder")
                SELECT "ParentId", "ChildId", "ChildType", "SortOrder" FROM "LinkedChildren" ORDER BY "ParentId", "ChildId";
                DROP TABLE "LinkedChildren";
                ALTER TABLE "NewLinkedChildren" RENAME TO "LinkedChildren";
                CREATE INDEX "IX_LinkedChildren_ChildId" ON "LinkedChildren" ("ChildId");

                CREATE TABLE "NewUserData" (
                    "ItemId" TEXT NOT NULL,
                    "UserId" TEXT NOT NULL,
                    "CustomDataKey" TEXT NOT NULL,
                    "AudioStreamIndex" INTEGER NULL,
                    "IsFavorite" INTEGER NOT NULL,
                    "IsInWatchlist" INTEGER NOT NULL,
                    "LastPlayedDate" TEXT NULL,
                    "Likes" INTEGER NULL,
                    "PlayCount" INTEGER NOT NULL,
                    "PlaybackPositionTicks" INTEGER NOT NULL,
                    "Played" INTEGER NOT NULL,
                    "Rating" REAL NULL,
                    "ResumeDismissedAt" TEXT NULL,
                    "RetentionDate" TEXT NULL,
                    "SubtitleStreamIndex" INTEGER NULL,
                    CONSTRAINT "PK_UserData" PRIMARY KEY ("ItemId", "UserId", "CustomDataKey"),
                    CONSTRAINT "FK_UserData_BaseItems_ItemId" FOREIGN KEY ("ItemId") REFERENCES "BaseItems" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_UserData_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
                ) WITHOUT ROWID;
                INSERT INTO "NewUserData" ("ItemId", "UserId", "CustomDataKey", "AudioStreamIndex", "IsFavorite", "IsInWatchlist", "LastPlayedDate", "Likes", "PlayCount", "PlaybackPositionTicks", "Played", "Rating", "ResumeDismissedAt", "RetentionDate", "SubtitleStreamIndex")
                SELECT "ItemId", "UserId", "CustomDataKey", "AudioStreamIndex", "IsFavorite", "IsInWatchlist", "LastPlayedDate", "Likes", "PlayCount", "PlaybackPositionTicks", "Played", "Rating", "ResumeDismissedAt", "RetentionDate", "SubtitleStreamIndex" FROM "UserData" ORDER BY "ItemId", "UserId", "CustomDataKey";
                DROP TABLE "UserData";
                ALTER TABLE "NewUserData" RENAME TO "UserData";
                CREATE INDEX "IX_UserData_UserId" ON "UserData" ("UserId") WHERE "PlaybackPositionTicks" > 0;
                CREATE INDEX "IX_UserData_UserId_IsFavorite_ItemId" ON "UserData" ("UserId", "IsFavorite", "ItemId");
                CREATE INDEX "IX_UserData_UserId_Played_ItemId" ON "UserData" ("UserId", "Played", "ItemId");
                """);
        }
    }
}
