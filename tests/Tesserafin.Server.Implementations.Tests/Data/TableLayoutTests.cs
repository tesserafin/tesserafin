using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Tesserafin.Database.Implementations;
using Tesserafin.Server.Integration.Tests.Data;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Data;

/// <summary>
/// Checks how the tables are stored.
/// </summary>
public class TableLayoutTests
{
    // Entity Framework does not know this option. A migration that it generates to rebuild one of these tables
    // would lose it without a word.
    [Fact]
    public void LinkTables_AreStoredInTheOrderOfTheirKey()
    {
        using var database = new MigratedSqliteDatabase();
        using var context = database.CreateDbContext();

        Assert.Equal(
            ["AncestorIds", "BaseItemImageInfos", "BaseItemProviders", "ItemValuesMap", "LinkedChildren", "PeopleBaseItemMap", "Peoples", "UserData"],
            context.Database.SqlQuery<string>($"SELECT name AS Value FROM pragma_table_list WHERE schema = 'main' AND wr = 1 ORDER BY name"));
    }

    // SQLite follows each of them when it deletes a row, for example an item.
    [Fact]
    public void ForeignKeys_AreFollowedWithAnIndex()
    {
        using var database = new MigratedSqliteDatabase();
        using var context = database.CreateDbContext();

        var plans = Rows(context, "SELECT t.name AS tableName, k.\"from\" AS keyName FROM sqlite_master t, pragma_foreign_key_list(t.name) k WHERE t.type = 'table'")
            .Select(key => Rows(context, $"EXPLAIN QUERY PLAN SELECT 1 FROM \"{key["tableName"]}\" WHERE \"{key["keyName"]}\" = 'id'").Single()["detail"])
            .ToArray();

        Assert.NotEmpty(plans);
        Assert.All(plans, plan => Assert.StartsWith("SEARCH ", plan, StringComparison.Ordinal));
    }

    [Fact]
    public void Upgrade_KeepsTheLinks_AndForgetsEmptyIds()
    {
        string[] tables = ["AncestorIds", "BaseItemProviders", "ItemValuesMap", "LinkedChildren", "UserData"];
        using var database = new MigratedSqliteDatabase("20261225160511_OneRowPerPerson");
        List<Dictionary<string, string>>[] before;
        using (var context = database.CreateDbContext())
        {
            var user = Guid.NewGuid().ToString().ToUpperInvariant();
            LegacySchemaRows.Insert(context.Database.GetDbConnection().DataSource, "Users", new Dictionary<string, object> { ["Id"] = user });
            context.Database.ExecuteSql(
                $"""
                INSERT INTO BaseItems (Id, Type, ChannelId, SeasonId, SeriesId, IsFolder, IsInMixedFolder, IsLocked, IsMovie, IsRepeat, IsSeries, IsVirtualItem) VALUES
                    ('film', 'Film', {Guid.Empty}, NULL, NULL, 0, 0, 0, 0, 0, 0, 0),
                    ('episode', 'Episode', {Guid.Empty}, {Guid.Empty}, 'series', 0, 0, 0, 0, 0, 0, 0),
                    ('program', 'Program', 'channel', NULL, NULL, 0, 0, 0, 0, 0, 0, 0);
                INSERT INTO AncestorIds (ItemId, ParentItemId) VALUES ('film', 'program'), ('episode', 'film');
                INSERT INTO BaseItemProviders (ItemId, ProviderId, ProviderValue) VALUES ('film', 'Tmdb', '1'), ('film', 'Imdb', 'tt1'), ('episode', 'Tmdb', '1');
                INSERT INTO ItemValues (ItemValueId, Type, Value, CleanValue) VALUES ('v', 2, 'Drama', 'drama');
                INSERT INTO ItemValuesMap (ItemId, ItemValueId) VALUES ('film', 'v'), ('episode', 'v');
                INSERT INTO LinkedChildren (ParentId, ChildId, ChildType, SortOrder) VALUES ('film', 'program', 1, 3), ('film', 'episode', 0, NULL);
                INSERT INTO UserData (ItemId, UserId, CustomDataKey, AudioStreamIndex, IsFavorite, IsInWatchlist, LastPlayedDate, Likes, PlayCount, PlaybackPositionTicks, Played, Rating, ResumeDismissedAt, RetentionDate, SubtitleStreamIndex)
                VALUES ('film', {user}, 'key', 1, 1, 0, '2026-01-02', 0, 5, 77, 1, 8.5, '2026-01-03', '2026-01-04', 2), ('film', {user}, 'other', NULL, 0, 1, NULL, NULL, 0, 0, 0, NULL, NULL, NULL, NULL);
                """);
            before = [.. tables.Select(table => Rows(context, $"SELECT * FROM {table} ORDER BY 1, 2"))];
            context.Database.Migrate();
        }

        using var upgraded = database.CreateDbContext();
        Assert.All(before, rows => Assert.NotEmpty(rows));
        foreach (var (table, rows) in tables.Zip(before))
        {
            Assert.Equivalent(rows, Rows(upgraded, $"SELECT * FROM {table}"), strict: true);
        }

        Assert.Equal(
            ["episode - - series", "film - - -", "program channel - -"],
            upgraded.Database.SqlQuery<string>($"SELECT Id || ' ' || ifnull(ChannelId, '-') || ' ' || ifnull(SeasonId, '-') || ' ' || ifnull(SeriesId, '-') AS Value FROM BaseItems WHERE Type <> 'PLACEHOLDER' ORDER BY Id"));
    }

    private static List<Dictionary<string, string>> Rows(TesserafinDbContext context, string sql)
    {
        context.Database.OpenConnection();
        using var command = context.Database.GetDbConnection().CreateCommand();
#pragma warning disable CA2100 // Every statement is written above.
        command.CommandText = sql;
#pragma warning restore CA2100
        using var reader = command.ExecuteReader();
        var rows = new List<Dictionary<string, string>>();
        while (reader.Read())
        {
            rows.Add(Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, column => Convert.ToString(reader.GetValue(column), CultureInfo.InvariantCulture)!));
        }

        return rows;
    }
}
