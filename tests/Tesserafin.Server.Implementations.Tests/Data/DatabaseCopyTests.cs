using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Database.Providers.Sqlite;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Data;

/// <summary>
/// The copy of the database that is taken before a migration, and put back when it fails.
/// </summary>
public sealed class DatabaseCopyTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("tesserafin-copy-").FullName;
    private readonly SqliteConnection _connection;
    private readonly SqliteDatabaseProvider _provider;

    public DatabaseCopyTests()
    {
        var paths = new Mock<IApplicationPaths>();
        paths.Setup(p => p.DataPath).Returns(_directory);
        _provider = new SqliteDatabaseProvider(paths.Object, NullLogger<SqliteDatabaseProvider>.Instance);

        // Open for the whole test, as in a running server: its changes stay in the write-ahead log.
        _connection = new SqliteConnection($"Data Source={Path.Combine(_directory, "tesserafin.db")};Pooling=False");
        _connection.Open();
        Execute("PRAGMA journal_mode = 'wal'; PRAGMA wal_autocheckpoint = 0; CREATE TABLE Notes (Text TEXT); INSERT INTO Notes VALUES ('before')");
    }

    public void Dispose()
    {
        _connection.Dispose();
        Directory.Delete(_directory, true);
    }

    [Fact]
    public void RestoredCopy_HoldsWhatWasInTheWriteAheadLog_AndNothingLater()
    {
        var copy = _provider.SaveCopy();
        Execute("UPDATE Notes SET Text = 'after'; CREATE TABLE Later (Id INTEGER)");

        _provider.RestoreCopy(copy);

        Assert.Equal("before", Execute("SELECT Text FROM Notes"));
        Assert.Equal(1L, Execute("SELECT count(*) FROM sqlite_master"));
        Assert.Equal("ok", Execute("PRAGMA integrity_check"));
    }

    [Fact]
    public void DamagedCopy_LeavesTheDatabaseAsItIs()
    {
        Execute("CREATE INDEX NotesByText ON Notes (Text)");
        var copy = _provider.SaveCopy();
        using (var file = File.OpenWrite(copy))
        {
            // The last page is the one of the index. Without its entries, it does not match the table.
            file.Position = file.Length - 4096;
            file.Write(new byte[4096]);
        }

        Assert.ThrowsAny<Exception>(() => _provider.RestoreCopy(copy));

        Assert.Equal("before", Execute("SELECT Text FROM Notes"));
        Assert.Equal("ok", Execute("PRAGMA integrity_check"));
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Constant statements of this test.")]
    private object? Execute(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }
}
