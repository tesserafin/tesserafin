using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Tesserafin.Database.Implementations;
using Tesserafin.Server.Integration.Tests.Data;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Data;

public sealed class DatabaseMaintenanceTests : IDisposable
{
    private readonly MigratedSqliteDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public void Statistics_DescribeEveryIndexOfTheirTables()
    {
        using var context = _database.CreateDbContext();
        var indexes = context.Database.SqlQuery<string>(
            $"""
            SELECT t.name || ' ' || CASE WHEN t.wr AND i.origin = 'pk' THEN t.name ELSE i.name END || ', columns: ' || (SELECT COUNT(*) FROM pragma_index_info(i.name)) AS Value
            FROM pragma_table_list AS t, pragma_index_list(t.name) AS i
            WHERE t.name IN (SELECT tbl FROM sqlite_stat1)
            ORDER BY 1
            """).ToArray();

        // The number of rows, then a number for each column of the index.
        var statistics = context.Database.SqlQuery<string>(
            $"SELECT tbl || ' ' || idx || ', columns: ' || (length(stat) - length(replace(stat, ' ', ''))) AS Value FROM sqlite_stat1 ORDER BY 1").ToArray();

        Assert.Equal(indexes, statistics);
        Assert.Contains(statistics, line => line.StartsWith("BaseItems ", StringComparison.Ordinal));
    }

    [Fact]
    public void Statistics_ReplaceTheMeasuredOnes_ForEveryConnectionOfThePool()
    {
        AddActivity(500);
        using (var context = _database.CreateDbContext())
        {
            context.Database.ExecuteSqlRaw("ANALYZE");
            SqliteConnection.ClearPool((SqliteConnection)context.Database.GetDbConnection());
        }

        Assert.All(PlansOfAFilterThatKeepsEverything(), plan => Assert.StartsWith("SCAN", plan, StringComparison.Ordinal));

        using (var context = _database.CreateDbContext())
        {
            _database.Provider.WriteStatistics(context);
        }

        Assert.All(PlansOfAFilterThatKeepsEverything(), plan => Assert.StartsWith("SEARCH", plan, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Optimisation_RewritesTheFile_OnlyWhenAQuarterOfItIsFree()
    {
        AddActivity(4000);
        DeleteActivity(400);

        await _database.Provider.RunScheduledOptimisation(TestContext.Current.CancellationToken);

        var (size, free) = Pages();
        Assert.NotEqual(0, free);

        DeleteActivity(4000);
        await _database.Provider.RunScheduledOptimisation(TestContext.Current.CancellationToken);

        var (newSize, newFree) = Pages();
        Assert.Equal(0, newFree);
        Assert.True(newSize < size, $"{size} pages before, {newSize} after");
    }

    private void AddActivity(int count)
    {
        using var context = _database.CreateDbContext();
        context.Database.ExecuteSql(
            $"""
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {count})
            INSERT INTO ActivityLogs (Name, Type, UserId, DateCreated, LogSeverity, RowVersion)
            SELECT 'activity ' || i || hex(randomblob(100)), 'type', '', '2026-01-01', 2, 0 FROM n
            """);
    }

    private void DeleteActivity(int count)
    {
        using var context = _database.CreateDbContext();
        context.Database.ExecuteSql($"DELETE FROM ActivityLogs WHERE Id IN (SELECT Id FROM ActivityLogs ORDER BY Id LIMIT {count})");
    }

    // On two connections at once: the one that writes the statistics is only one of the pool.
    private string[] PlansOfAFilterThatKeepsEverything()
    {
        using var context = _database.CreateDbContext();
        using var other = _database.CreateDbContext();
        return [PlanOfAFilterThatKeepsEverything(context), PlanOfAFilterThatKeepsEverything(other)];
    }

    private static string PlanOfAFilterThatKeepsEverything(TesserafinDbContext context)
    {
        context.Database.OpenConnection();
        using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN SELECT Name FROM ActivityLogs WHERE DateCreated = '2026-01-01'";
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        return reader.GetString(3);
    }

    private (long Size, long Free) Pages()
    {
        using var context = _database.CreateDbContext();
        return (context.Database.SqlQuery<long>($"SELECT page_count AS Value FROM pragma_page_count").Single(), context.Database.SqlQuery<long>($"SELECT freelist_count AS Value FROM pragma_freelist_count").Single());
    }
}
