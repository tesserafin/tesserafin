using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Tesserafin.Database.Implementations;
using Tesserafin.Database.Implementations.Locking;
using Tesserafin.Database.Providers.Sqlite;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Data;

/// <summary>
/// The migration that drops <c>Users.SyncPlayAccess</c> with SyncPlay, on a SQLite file migrated to the
/// schema before it and holding a user with every column set, plus the permission and preference rows
/// that cascade from it: the column goes, and every other user setting and child row is kept as it was.
/// </summary>
public sealed class DropUserSyncPlayAccessMigrationTests : IDisposable
{
    private const string PreviousMigration = "20261128175938_DropUserCastReceiverId";
    private const string Column = "SyncPlayAccess";

    private static readonly string[] _childTables = ["Permissions", "Preferences", "AccessSchedules"];

    private readonly string _directory;
    private readonly string _databasePath;
    private readonly DbContextOptions<TesserafinDbContext> _dbOptions;

    public DropUserSyncPlayAccessMigrationTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "tesserafin-syncplay-drop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _databasePath = Path.Combine(_directory, "tesserafin.db");
        _dbOptions = new DbContextOptionsBuilder<TesserafinDbContext>()
            .UseSqlite($"Data Source={_databasePath}", f => f.MigrationsAssembly(typeof(SqliteDatabaseProvider).Assembly))
            .Options;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, true);
    }

    [Fact]
    public void Up_DropsTheColumnAndKeepsEveryOtherUserSettingAndChildRow()
    {
        using (var context = CreateDbContext())
        {
            context.GetService<IMigrator>().Migrate(PreviousMigration);
        }

        Assert.Contains(Column, ReadColumns("Users"));
        var userId = SeedUser();
        var userBefore = ReadRow("Users", "Id", userId);
        var childrenBefore = _childTables.ToDictionary(table => table, table => ReadRows(table, "UserId", userId));
        Assert.Equal(2L, userBefore[Column]);
        Assert.All(childrenBefore.Values, rows => Assert.NotEmpty(rows));

        using (var context = CreateDbContext())
        {
            context.Database.Migrate();
        }

        Assert.DoesNotContain(Column, ReadColumns("Users"));
        var userAfter = ReadRow("Users", "Id", userId);
        Assert.Equal(userBefore.Where(entry => entry.Key != Column).OrderBy(entry => entry.Key), userAfter.OrderBy(entry => entry.Key));
        foreach (var table in _childTables)
        {
            Assert.Equal(childrenBefore[table], ReadRows(table, "UserId", userId));
        }

        // The EF model reads the migrated user, with its settings.
        using (var context = CreateDbContext())
        {
            var user = context.Users.Include(u => u.Permissions).Include(u => u.Preferences).Single();
            Assert.Equal("viewer", user.Username);
            Assert.Equal(7, user.MaxActiveSessions);
            Assert.NotEmpty(user.Permissions);
            Assert.NotEmpty(user.Preferences);
        }
    }

    [Fact]
    public void Down_RestoresTheColumnAndKeepsTheUser()
    {
        using (var context = CreateDbContext())
        {
            context.GetService<IMigrator>().Migrate(PreviousMigration);
        }

        var userId = SeedUser();
        using (var context = CreateDbContext())
        {
            context.Database.Migrate();
            context.GetService<IMigrator>().Migrate(PreviousMigration);
        }

        Assert.Contains(Column, ReadColumns("Users"));
        Assert.Equal("viewer", ReadRow("Users", "Id", userId)["Username"]);
    }

    /// <summary>
    /// Inserts, with raw SQL against the schema of <see cref="PreviousMigration"/>, a user with every
    /// column set (SyncPlay access <c>None</c> = 2, a non-default value) and one row in each child table.
    /// </summary>
    private string SeedUser()
    {
        var userId = Guid.NewGuid().ToString().ToUpperInvariant();
        LegacySchemaRows.Insert(_databasePath, "Users", new Dictionary<string, object>
        {
            ["Id"] = userId,
            ["Username"] = "viewer",
            ["AuthenticationProviderId"] = "auth",
            ["PasswordResetProviderId"] = "reset",
            ["MaxActiveSessions"] = 7,
            ["InvalidLoginAttemptCount"] = 3,
            [Column] = 2,
        });
        LegacySchemaRows.Insert(_databasePath, "Permissions", new Dictionary<string, object> { ["UserId"] = userId, ["Kind"] = 5, ["Value"] = 1 });
        LegacySchemaRows.Insert(_databasePath, "Preferences", new Dictionary<string, object> { ["UserId"] = userId, ["Kind"] = 3, ["Value"] = "kept" });
        LegacySchemaRows.Insert(_databasePath, "AccessSchedules", new Dictionary<string, object> { ["UserId"] = userId, ["DayOfWeek"] = 1, ["StartHour"] = 8.0, ["EndHour"] = 20.0 });
        return userId;
    }

    private List<string> ReadColumns(string table)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
#pragma warning disable CA2100 // The table name is a test constant.
        command.CommandText = $"SELECT name FROM pragma_table_info('{table}')";
#pragma warning restore CA2100
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    private Dictionary<string, object?> ReadRow(string table, string key, string value)
        => Assert.Single(ReadRows(table, key, value));

    private List<Dictionary<string, object?>> ReadRows(string table, string key, string value)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Table and column names are test constants; the value is a parameter.
        command.CommandText = $"SELECT * FROM \"{table}\" WHERE \"{key}\" = $value ORDER BY rowid";
#pragma warning restore CA2100
        command.Parameters.AddWithValue("$value", value);
        using var reader = command.ExecuteReader();
        var rows = new List<Dictionary<string, object?>>();
        while (reader.Read())
        {
            var row = new Dictionary<string, object?>();
            for (var i = 0; i < reader.FieldCount; i++)
            {
                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            }

            rows.Add(row);
        }

        return rows;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();
        return connection;
    }

    private TesserafinDbContext CreateDbContext()
    {
        return new TesserafinDbContext(
            _dbOptions,
            NullLogger<TesserafinDbContext>.Instance,
            new SqliteDatabaseProvider(null!, NullLogger<SqliteDatabaseProvider>.Instance),
            new NoLockBehavior(NullLogger<NoLockBehavior>.Instance));
    }
}
