using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Database.Implementations;
using Tesserafin.Database.Implementations.DbConfiguration;
using Tesserafin.Database.Providers.Sqlite;
using Tesserafin.Server.Implementations.Tests.Data;
using Tesserafin.Server.ServerSetupApp;
using Xunit;

namespace Tesserafin.Server.Tests;

/// <summary>
/// The start of a server on each database it can meet: none, one of an older version, one it must refuse.
/// </summary>
public sealed class DatabaseMigratorTests : IDisposable
{
    private const string LastOf030 = "20261211130532_AddWatchlistAndResumeDismissal";

    private readonly string _directory = Directory.CreateTempSubdirectory("tesserafin-migrator-").FullName;
    private readonly SqliteDatabaseProvider _provider;
    private readonly DbContextOptions<TesserafinDbContext> _options;

    public DatabaseMigratorTests()
    {
        var paths = new Mock<IApplicationPaths>();
        paths.Setup(p => p.DataPath).Returns(_directory);
        _provider = new SqliteDatabaseProvider(paths.Object, NullLogger<SqliteDatabaseProvider>.Instance);
        var builder = new DbContextOptionsBuilder<TesserafinDbContext>();
        _provider.Initialise(builder, new DatabaseConfigurationOptions { DatabaseType = "Tesserafin-SQLite" });
        _options = builder.Options;
    }

    private string DatabasePath => Path.Combine(_directory, "tesserafin.db");

    private string[] Backups => Directory.Exists(Path.Combine(_directory, "SQLiteBackups"))
        ? Directory.GetFiles(Path.Combine(_directory, "SQLiteBackups"))
        : [];

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, true);
    }

    [Fact]
    public async Task NoDatabase_IsCreatedWithTheWholeSchema()
    {
        await MigrateAsync();

        await using var context = CreateContext();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken));
        Assert.Equal("wal", Scalar("PRAGMA journal_mode"));
        Assert.Equal("PLACEHOLDER", Scalar("SELECT Type FROM BaseItems"));
        Assert.Empty(Backups);
    }

    [Fact]
    public async Task CurrentDatabase_OnlyGetsTheStatisticsOfThisServer()
    {
        const string Statistics = "SELECT group_concat(idx || ' ' || stat) FROM sqlite_stat1";
        await MigrateAsync();
        var schema = Schema();
        var statistics = Scalar(Statistics);
        Execute("ANALYZE");
        Assert.NotEqual(statistics, Scalar(Statistics));

        await MigrateAsync();

        Assert.Equal(schema, Schema());
        Assert.Equal(statistics, Scalar(Statistics));
        Assert.Empty(Backups);
    }

    [Fact]
    public async Task DatabaseOf030_KeepsItsDataAndGetsTheSchemaOfANewOne()
    {
        await MigrateAsync();
        var expected = Schema();
        SqliteConnection.ClearAllPools();
        File.Delete(DatabasePath);
        await CreateDatabaseOf030Async();
        var before = Schema();
        var backups = Directory.CreateDirectory(Path.Combine(_directory, "SQLiteBackups")).FullName;
        await File.WriteAllTextAsync(Path.Combine(backups, "20261201000000000_tesserafin.db"), "of the migrations before", TestContext.Current.CancellationToken);
        var other = Path.Combine(backups, "before-the-move_tesserafin.db");
        await File.WriteAllTextAsync(other, "made by a person", TestContext.Current.CancellationToken);

        await MigrateAsync();

        Assert.Equal(expected, Schema());
        Assert.Equal("kept", Scalar("SELECT CustomName FROM DeviceOptions"));
        Assert.Equal("0 first,1 second", Scalar("SELECT group_concat(Position || ' ' || Path) FROM (SELECT * FROM BaseItemImageInfos ORDER BY Position)"));
        Assert.NotNull(Scalar("SELECT stat FROM sqlite_stat1 WHERE tbl = 'BaseItemImageInfos'"));

        // The copy is the way back to the version before.
        SqliteConnection.ClearAllPools();
        File.Copy(Assert.Single(Backups, path => path != other), DatabasePath, true);
        Assert.True(File.Exists(other));
        File.Delete(DatabasePath + "-wal");
        File.Delete(DatabasePath + "-shm");
        Assert.Equal(before, Schema());
        Assert.Equal("kept", Scalar("SELECT CustomName FROM DeviceOptions"));
    }

    [Fact]
    public async Task UsersOf030_SeeNothingThatWasBlocked_AndNoAccountOpensWithoutAPassword()
    {
        const string Default = "Tesserafin.Server.Implementations.Users.DefaultAuthenticationProvider";
        await CreateDatabaseOf030Async();
        AddUserOf030("free", Default, null, blocked: string.Empty);
        AddUserOf030("child", Default, "hash", blocked: "a-library");
        AddUserOf030("directory", "Somewhere.Else", null, blocked: string.Empty);
        AddUserOf030("directory-with-password", "Somewhere.Else", "hash", blocked: string.Empty);

        await MigrateAsync();

        // Disabled, all libraries, all channels, then the chosen libraries.
        const string Rights = "SELECT (SELECT group_concat(Value, '') FROM (SELECT Value FROM Permissions WHERE UserId = u.Id ORDER BY Kind)) || (SELECT group_concat(Value, ',') FROM Preferences WHERE UserId = u.Id) FROM Users u WHERE Username = ";
        Assert.Equal("011chosen", Scalar(Rights + "'free'"));
        Assert.Equal("010", Scalar(Rights + "'child'"));
        Assert.Equal("111chosen", Scalar(Rights + "'directory'"));
        Assert.Equal("011chosen", Scalar(Rights + "'directory-with-password'"));
    }

    [Fact]
    public async Task ServerKilledDuringAMigration_TheNextStartDoesNotWaitForItsLock()
    {
        await CreateDatabaseOf030Async();
        Execute("INSERT INTO __EFMigrationsLock VALUES (1, '2026-12-25')");

        await MigrateAsync().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal("kept", Scalar("SELECT CustomName FROM DeviceOptions"));
    }

    [Fact]
    public async Task ServerKilledDuringItsFirstStart_TheNextStartCreatesTheDatabase()
    {
        Execute("CREATE TABLE __EFMigrationsLock (Id INTEGER NOT NULL PRIMARY KEY, Timestamp TEXT NOT NULL); INSERT INTO __EFMigrationsLock VALUES (1, '2026-12-25')");

        await MigrateAsync().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal("PLACEHOLDER", Scalar("SELECT Type FROM BaseItems"));
    }

    [Fact]
    public async Task FailedMigration_PutsTheDatabaseBack()
    {
        await CreateDatabaseOf030Async();
        Execute("CREATE TABLE SeriesTrackPreferences (Id INTEGER)");
        var before = Schema();

        await Assert.ThrowsAnyAsync<Exception>(MigrateAsync);

        Assert.Equal(before, Schema());
        Assert.Empty(Backups);
        Assert.Equal("kept", Scalar("SELECT CustomName FROM DeviceOptions"));
        Assert.Equal(LastOf030, Scalar("SELECT max(MigrationId) FROM __EFMigrationsHistory"));
    }

    [Fact]
    public async Task DatabaseOlderThan030_IsRefusedUnchanged()
    {
        await CreateDatabaseOf030Async();
        Execute($"DELETE FROM __EFMigrationsHistory WHERE MigrationId = '{LastOf030}'");
        var before = Schema();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(MigrateAsync);

        Assert.Contains("older than 0.3.0", error.Message, StringComparison.Ordinal);
        Assert.Equal(before, Schema());
    }

    [Fact]
    public async Task DatabaseOfANewerServer_IsRefused()
    {
        await MigrateAsync();
        Execute("INSERT INTO __EFMigrationsHistory VALUES ('20991231235959_Future', '99.0.0')");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(MigrateAsync);

        Assert.Contains("20991231235959_Future", error.Message, StringComparison.Ordinal);
    }

    private async Task CreateDatabaseOf030Async()
    {
        await using var context = CreateContext();
        await context.Database.MigrateAsync(LastOf030);

        // 0.3.0 also recorded the steps that led there.
        Execute("INSERT INTO __EFMigrationsHistory VALUES ('20250420050000_DisableTranscodingThrottling', '0.3.0'), ('20261205193111_DropUserSyncPlayAccess', '10.0.9')");
        Execute("INSERT INTO DeviceOptions (DeviceId, CustomName) VALUES ('d', 'kept')");
        Execute("INSERT INTO BaseItemImageInfos (Id, ItemId, ImageType, Path, Width, Height) SELECT 'b', Id, 2, 'first', 0, 0 FROM BaseItems UNION ALL SELECT 'a', Id, 2, 'second', 0, 0 FROM BaseItems");
    }

    private void AddUserOf030(string name, string authenticationProvider, string? password, string blocked)
    {
        var id = Guid.NewGuid().ToString().ToUpperInvariant();
        LegacySchemaRows.Insert(DatabasePath, "Users", new Dictionary<string, object>
        {
            ["Id"] = id,
            ["Username"] = name,
            ["NormalizedUsername"] = name.ToUpperInvariant(),
            ["AuthenticationProviderId"] = authenticationProvider,
            ["Password"] = (object?)password ?? DBNull.Value
        });

        // Disabled, may play (gone since), all channels, all libraries.
        foreach (var (kind, value) in new[] { (2, 0), (7, 1), (15, 1), (16, 1) })
        {
            LegacySchemaRows.Insert(DatabasePath, "Permissions", new Dictionary<string, object> { ["UserId"] = id, ["Kind"] = kind, ["Value"] = value });
        }

        foreach (var (kind, value) in new[] { (2, blocked), (5, "chosen") })
        {
            LegacySchemaRows.Insert(DatabasePath, "Preferences", new Dictionary<string, object> { ["UserId"] = id, ["Kind"] = kind, ["Value"] = value });
        }
    }

    private Task MigrateAsync()
    {
        var contexts = new Mock<IDbContextFactory<TesserafinDbContext>>();
        contexts.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CreateContext);
        return new DatabaseMigrator(contexts.Object, _provider, new StartupLogger<DatabaseMigrator>(NullLogger<DatabaseMigrator>.Instance), NullLogger<DatabaseMigrator>.Instance).MigrateAsync();
    }

    private TesserafinDbContext CreateContext()
        => new(_options, NullLogger<TesserafinDbContext>.Instance, _provider);

    private string Schema()
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT group_concat(name || ' ' || coalesce(sql, ''), char(10)) FROM (SELECT * FROM sqlite_master WHERE name NOT LIKE 'sqlite_stat%' AND name <> '__EFMigrationsLock' AND tbl_name <> '__EFMigrationsLock' ORDER BY type, name)";
        return (string)command.ExecuteScalar()!;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Constant statements of this test.")]
    private string? Scalar(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar()?.ToString();
    }

    private void Execute(string sql) => Scalar(sql);
}
