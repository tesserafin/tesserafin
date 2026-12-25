using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.SystemBackupService;
using Tesserafin.Database.Implementations;
using Tesserafin.Database.Implementations.DbConfiguration;
using Tesserafin.Database.Providers.Sqlite;
using Tesserafin.Server.Implementations.FullSystemBackup;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.FullSystemBackup;

/// <summary>
/// A backup is made on a server, then restored on it or on another one.
/// </summary>
public sealed class BackupRoundTripTests : IDisposable
{
    private const string OlderMigration = "20261221145956_PasskeyCredentials";
    private const string Names = "SELECT group_concat(Name) FROM (SELECT Name FROM Peoples ORDER BY Name)";

    private readonly DirectoryInfo _tmp = Directory.CreateTempSubdirectory("backup-round-trip-");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _tmp.Delete(true);
    }

    [Fact]
    public async Task Restore_PutsTheDatabaseAndTheFilesBack()
    {
        var server = NewServer("a");
        server.Migrate();
        server.AddPerson("before");
        server.Settings = "before";
        var backup = await server.BackupAsync();
        Assert.StartsWith("tesserafin-backup-", Path.GetFileName(backup), StringComparison.Ordinal);
        server.AddPerson("after");
        server.Settings = "after";

        await server.Backups.RestoreBackupAsync(backup);

        Assert.Equal("before", server.Scalar(Names));
        Assert.Equal("before", server.Settings);
        Assert.Equal(["tesserafin.db"], server.DatabaseFiles);
    }

    [Fact]
    public async Task RestoreOfAnOlderBackup_OnANewServer_IsMigratedByItsNextStart()
    {
        var older = NewServer("older");
        older.Migrate(OlderMigration);
        older.Scalar("INSERT INTO Peoples (Id, Name, PersonType) VALUES ('6E0B4B0C-6C5E-4C7C-9C39-0A8A4F0F2F11', 'kept', 'Actor')");
        var server = NewServer("new");

        await server.Backups.RestoreBackupAsync(await older.BackupAsync());
        server.Migrate();

        Assert.Equal("kept", server.Scalar(Names));
        Assert.Equal("wal", server.Scalar("PRAGMA journal_mode"));
    }

    [Fact]
    public async Task RestoreOfADamagedDatabase_LeavesTheServerAsItIs()
    {
        var server = NewServer("a");
        server.Migrate();
        var backup = await server.BackupAsync();
        await using (var archive = await ZipFile.OpenAsync(backup, ZipArchiveMode.Update, TestContext.Current.CancellationToken))
        await using (var database = await archive.GetEntry("Database/tesserafin.db")!.OpenAsync(TestContext.Current.CancellationToken))
        {
            database.Position = database.Length / 2;
            await database.WriteAsync(new byte[database.Length / 4], TestContext.Current.CancellationToken);
        }

        server.AddPerson("after");
        server.Settings = "after";

        await Assert.ThrowsAnyAsync<Exception>(() => server.Backups.RestoreBackupAsync(backup));

        Assert.Equal("after", server.Scalar(Names));
        Assert.Equal("after", server.Settings);
        Assert.Equal(["tesserafin.db"], server.DatabaseFiles);
    }

    [Fact]
    public async Task BackupOfANewerSchema_IsRefusedBeforeTheServerStops()
    {
        var server = NewServer("a");
        server.Migrate();
        server.Scalar("INSERT INTO __EFMigrationsHistory VALUES ('20991231235959_Future', '99.0.0')");
        var backup = await server.BackupAsync();
        server.AddPerson("after");

        Assert.Null(await server.Backups.GetBackupManifest(backup));
        Assert.Empty(await server.Backups.EnumerateBackups());
        await Assert.ThrowsAsync<NotSupportedException>(() => server.Backups.RestoreBackupAsync(backup));

        Assert.Equal("after", server.Scalar(Names));
    }

    [Fact]
    public async Task BackupWithoutTheDatabase_RestoresTheFilesOnly()
    {
        var server = NewServer("a");
        server.Migrate();
        server.Settings = "before";
        var backup = await server.BackupAsync(database: false);
        server.AddPerson("after");
        server.Settings = "after";

        await server.Backups.RestoreBackupAsync(backup);

        Assert.Equal("after", server.Scalar(Names));
        Assert.Equal("before", server.Settings);
    }

    private TestServer NewServer(string name) => new(_tmp.CreateSubdirectory(name).FullName);

    private sealed class TestServer
    {
        private readonly string _root;
        private readonly SqliteDatabaseProvider _provider;
        private readonly DbContextOptions<TesserafinDbContext> _options;

        public TestServer(string root)
        {
            _root = root;
            var paths = new Mock<IServerApplicationPaths>();
            paths.SetupGet(p => p.ProgramDataPath).Returns(root);
            paths.SetupGet(p => p.ConfigurationDirectoryPath).Returns(Folder("config"));
            paths.SetupGet(p => p.DataPath).Returns(Folder("data"));
            paths.SetupGet(p => p.BackupPath).Returns(Folder("backups"));
            paths.SetupGet(p => p.RootFolderPath).Returns(Folder("root"));
            paths.SetupGet(p => p.InternalMetadataPath).Returns(Folder("metadata"));
            paths.SetupGet(p => p.DefaultInternalMetadataPath).Returns(Folder("metadata-default"));
            paths.SetupGet(p => p.CachePath).Returns(Folder("cache"));
            paths.SetupGet(p => p.LogDirectoryPath).Returns(Folder("log"));

            _provider = new SqliteDatabaseProvider(paths.Object, NullLogger<SqliteDatabaseProvider>.Instance);
            var builder = new DbContextOptionsBuilder<TesserafinDbContext>();
            _provider.Initialise(builder, new DatabaseConfigurationOptions { DatabaseType = "Tesserafin-SQLite" });
            _options = builder.Options;

            var contexts = new Mock<IDbContextFactory<TesserafinDbContext>>();
            contexts.Setup(f => f.CreateDbContext()).Returns(CreateContext);
            contexts.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CreateContext);

            Backups = new BackupService(
                NullLogger<BackupService>.Instance,
                Mock.Of<IServerApplicationHost>(h => h.ApplicationVersion == new Version(1, 0, 0, 0)),
                paths.Object,
                contexts.Object,
                _provider,
                Mock.Of<IHostApplicationLifetime>(),
                Mock.Of<ILibraryScanCoordinator>());
        }

        public BackupService Backups { get; }

        public string Settings
        {
            get => File.ReadAllText(Path.Combine(_root, "config", "system.xml"));
            set => File.WriteAllText(Path.Combine(_root, "config", "system.xml"), value);
        }

        /// <summary>
        /// Gets the databases of the data directory: a copy that stays there is one too many.
        /// </summary>
        public string[] DatabaseFiles
            => Array.ConvertAll(Directory.GetFiles(Path.Combine(_root, "data"), "*.db", SearchOption.AllDirectories), file => Path.GetFileName(file));

        public void Migrate(string? lastMigration = null)
        {
            using var context = CreateContext();
            context.Database.Migrate(lastMigration);
        }

        public async Task<string> BackupAsync(bool database = true)
        {
            var manifest = await Backups.CreateBackupAsync(new BackupOptionsDto { Database = database });
            return manifest.Path;
        }

        public void AddPerson(string name)
            => Scalar($"INSERT INTO Peoples (Id, Name, CleanName, PersonType) VALUES ('{Guid.NewGuid().ToString().ToUpperInvariant()}', '{name}', '{name}', 'Actor')");

        [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Constant statements of this test.")]
        public string? Scalar(string sql)
        {
            using var connection = new SqliteConnection($"Data Source={Path.Combine(_root, "data", "tesserafin.db")};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return command.ExecuteScalar()?.ToString();
        }

        private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

        private TesserafinDbContext CreateContext() => new(_options, NullLogger<TesserafinDbContext>.Instance, _provider);
    }
}
