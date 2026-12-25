using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tesserafin.Database.Implementations;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Data;

public sealed class DatabaseMaintenanceTests : IDisposable
{
    private readonly MigratedSqliteDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Statistics_AreUsedByTheConnectionsOfThePool()
    {
        AddActivity(500);
        Assert.All(PlansOfAFilterThatKeepsEverything(), plan => Assert.StartsWith("SEARCH", plan, StringComparison.Ordinal));

        await _database.Provider.UpdateStatisticsAsync(TestContext.Current.CancellationToken);

        Assert.All(PlansOfAFilterThatKeepsEverything(), plan => Assert.StartsWith("SCAN", plan, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Statistics_FollowATableThatGrows_WhoeverReadsIt()
    {
        AddActivity(100);
        await _database.Provider.UpdateStatisticsAsync(TestContext.Current.CancellationToken);
        var before = Statistics();
        AddActivity(4000);

        await _database.Provider.UpdateStatisticsAsync(TestContext.Current.CancellationToken);

        Assert.NotEqual(before, Statistics());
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

    // On two connections at once: the update itself uses only one of the pool.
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

    private string Statistics()
    {
        using var context = _database.CreateDbContext();
        return context.Database.SqlQuery<string>($"SELECT stat AS Value FROM sqlite_stat1 WHERE tbl = 'ActivityLogs'").Single();
    }

    private (long Size, long Free) Pages()
    {
        using var context = _database.CreateDbContext();
        return (context.Database.SqlQuery<long>($"SELECT page_count AS Value FROM pragma_page_count").Single(), context.Database.SqlQuery<long>($"SELECT freelist_count AS Value FROM pragma_freelist_count").Single());
    }
}
