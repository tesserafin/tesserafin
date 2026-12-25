namespace Tesserafin.Database.Providers.Sqlite;

/// <summary>
/// What SQLite's query planner is told about the tables of the library.
/// </summary>
/// <remarks>
/// For each index: its number of rows, then how many of them have the same first column, the same first two
/// columns, and so on. The values are those of a library of 100,000 items with films, shows and music, whatever
/// the database holds ("Fixed results of ANALYZE" in https://www.sqlite.org/lang_analyze.html). Every server then
/// reads its library as the tests do. Measured on the server itself, they would describe an empty database during
/// its first scan, and SQLite would read whole tables for each item it adds. A table without statistics counts as
/// a large one whose indexes find a few rows.
/// </remarks>
internal static class PlannerStatistics
{
    /// <summary>
    /// Replaces the statistics of the database, and those of the connection that runs it.
    /// </summary>
    public const string Sql =
        """
        ANALYZE sqlite_schema;
        DELETE FROM sqlite_stat1;
        INSERT INTO sqlite_stat1 (tbl, idx, stat) VALUES
            ('BaseItems', 'sqlite_autoindex_BaseItems_1', '100000 1'),
            ('BaseItems', 'IX_BaseItems_OwnerId_ExtraType', '1000 3 1'),
            ('BaseItems', 'IX_BaseItems_ParentId', '100000 12'),
            ('BaseItems', 'IX_BaseItems_Path', '100000 1'),
            ('BaseItems', 'IX_BaseItems_PrimaryVersionId', '1000 1'),
            ('BaseItems', 'IX_BaseItems_SeriesId', '100000 80'),
            ('BaseItems', 'IX_BaseItems_TopParentId_Type_IsVirtualItem', '100000 25000 8000 8000'),
            ('BaseItems', 'IX_BaseItems_Type_ChannelId_StartDate', '20000 20000 200 1'),
            ('BaseItems', 'IX_BaseItems_Type_CleanName', '100000 8000 2'),
            ('BaseItems', 'IX_BaseItems_Type_SeriesPresentationUniqueKey_ParentIndexNumber_IndexNumber', '100000 8000 60 12 1'),
            ('BaseItems', 'IX_BaseItems_Type_TopParentId_PresentationUniqueKey', '100000 8000 7000 1'),
            ('BaseItems', 'IX_BaseItems_Type_TopParentId_SortName', '100000 8000 7000 2'),
            ('BaseItems', 'IX_BaseItems_Type_TopParentId_StartDate', '20000 20000 20000 5'),
            ('AncestorIds', 'AncestorIds', '400000 4 1'),
            ('AncestorIds', 'IX_AncestorIds_ParentItemId', '400000 50'),
            ('BaseItemImageInfos', 'BaseItemImageInfos', '150000 3 1'),
            ('BaseItemProviders', 'BaseItemProviders', '200000 3 1'),
            ('BaseItemProviders', 'IX_BaseItemProviders_ProviderId_ProviderValue', '200000 40000 1'),
            ('ItemValues', 'sqlite_autoindex_ItemValues_1', '5000 1'),
            ('ItemValues', 'IX_ItemValues_Type_CleanValue', '5000 1000 1'),
            ('ItemValues', 'IX_ItemValues_Type_Value', '5000 1000 1'),
            ('ItemValuesMap', 'ItemValuesMap', '500000 100 1'),
            ('ItemValuesMap', 'IX_ItemValuesMap_ItemId', '500000 5'),
            ('LinkedChildren', 'LinkedChildren', '10000 20 1'),
            ('LinkedChildren', 'IX_LinkedChildren_ChildId', '10000 1'),
            ('MediaStreamInfos', 'sqlite_autoindex_MediaStreamInfos_1', '300000 4 1'),
            ('PeopleBaseItemMap', 'PeopleBaseItemMap', '600000 8 1'),
            ('PeopleBaseItemMap', 'IX_PeopleBaseItemMap_PeopleId', '600000 20'),
            ('Peoples', 'Peoples', '30000 1'),
            ('Peoples', 'IX_Peoples_CleanName_PersonType', '30000 1 1'),
            ('UserData', 'UserData', '100000 2 1 1'),
            ('UserData', 'IX_UserData_UserId', '1000 200'),
            ('UserData', 'IX_UserData_UserId_IsFavorite_ItemId', '100000 20000 10000 1'),
            ('UserData', 'IX_UserData_UserId_Played_ItemId', '100000 20000 10000 1');
        ANALYZE sqlite_schema;
        """;
}
