using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.IO;
using Tesserafin.Controller;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.SystemBackupService;
using Tesserafin.Database.Implementations;
using Tesserafin.Extensions;
using Tesserafin.Server.Implementations.StorageHelpers;
using Tesserafin.Server.Implementations.SystemBackupService;

namespace Tesserafin.Server.Implementations.FullSystemBackup;

/// <summary>
/// Contains methods for creating and restoring backups.
/// </summary>
public class BackupService : IBackupService
{
    /// <summary>
    /// The free space without which no backup is made.
    /// </summary>
    public const long RequiredFreeSpace = 5_368_709_115;

    private const string ManifestEntryName = "manifest.json";
    private const string DatabaseEntryName = "Database/tesserafin.db";
    private readonly ILogger<BackupService> _logger;
    private readonly IServerApplicationHost _applicationHost;
    private readonly IServerApplicationPaths _applicationPaths;
    private readonly IDbContextFactory<TesserafinDbContext> _contexts;
    private readonly ITesserafinDatabaseProvider _database;
    private readonly IHostApplicationLifetime _hostApplicationLifetime;
    private readonly ILibraryScanCoordinator _scans;
    private static readonly JsonSerializerOptions _serializerSettings = new JsonSerializerOptions(JsonSerializerDefaults.General)
    {
        AllowTrailingCommas = true,
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
    };

    private readonly Version _backupEngineVersion = new Version(0, 3, 0);

    /// <summary>
    /// Initializes a new instance of the <see cref="BackupService"/> class.
    /// </summary>
    /// <param name="logger">A logger.</param>
    /// <param name="applicationHost">The Application host.</param>
    /// <param name="applicationPaths">The application paths.</param>
    /// <param name="contexts">Tells the schema of the database.</param>
    /// <param name="database">Copies the database, and puts a copy back.</param>
    /// <param name="applicationLifetime">The SystemManager.</param>
    /// <param name="scans">Instance of the <see cref="ILibraryScanCoordinator"/> interface.</param>
    public BackupService(
        ILogger<BackupService> logger,
        IServerApplicationHost applicationHost,
        IServerApplicationPaths applicationPaths,
        IDbContextFactory<TesserafinDbContext> contexts,
        ITesserafinDatabaseProvider database,
        IHostApplicationLifetime applicationLifetime,
        ILibraryScanCoordinator scans)
    {
        _logger = logger;
        _applicationHost = applicationHost;
        _applicationPaths = applicationPaths;
        _contexts = contexts;
        _database = database;
        _hostApplicationLifetime = applicationLifetime;
        _scans = scans;
    }

    /// <inheritdoc/>
    public void ScheduleRestoreAndRestartServer(string archivePath)
    {
        _applicationHost.RestoreBackupPath = archivePath;
        _applicationHost.ShouldRestart = true;
        _applicationHost.NotifyPendingRestart();
        _ = Task.Run(async () =>
        {
            await Task.Delay(500).ConfigureAwait(false);
            _hostApplicationLifetime.StopApplication();
        });
    }

    /// <inheritdoc/>
    public async Task RestoreBackupAsync(string archivePath)
    {
        _logger.LogWarning("Begin restoring system to {BackupArchive}", archivePath); // Info isn't cutting it
        // The archive itself is not constrained to the managed backup directory: --restore-archive
        // lets an operator restore from any path they can name, and an operator who controls the
        // process command line is already process-equivalent. What is constrained is where the
        // archive's contents are allowed to land, which is enforced per entry below.
        if (!File.Exists(archivePath))
        {
            throw new FileNotFoundException($"Requested backup file '{archivePath}' does not exist.");
        }

        StorageHelper.TestCommonPathsForStorageCapacity(_applicationPaths, _logger);

        var fileStream = File.OpenRead(archivePath);
        await using (fileStream.ConfigureAwait(false))
        {
            using var zipArchive = new ZipArchive(fileStream, ZipArchiveMode.Read, false);
            var zipArchiveEntry = zipArchive.GetEntry(ManifestEntryName);

            if (zipArchiveEntry is null)
            {
                throw new NotSupportedException($"The loaded archive '{archivePath}' does not appear to be a Tesserafin backup as its missing the '{ManifestEntryName}'.");
            }

            BackupManifest? manifest;
            var manifestStream = await zipArchiveEntry.OpenAsync().ConfigureAwait(false);
            await using (manifestStream.ConfigureAwait(false))
            {
                manifest = await JsonSerializer.DeserializeAsync<BackupManifest>(manifestStream, _serializerSettings).ConfigureAwait(false);
            }

            if (GetRefusal(manifest!) is { } refusal)
            {
                throw new NotSupportedException($"The archive '{archivePath}' cannot be restored: {refusal}");
            }

            // The database goes first, and a damaged one is refused: the server then stays as it was.
            // The migrations of the next start bring it to the schema of this server.
            if (manifest!.Options.Database)
            {
                _logger.LogInformation("Restore the database");
                var databaseEntry = zipArchive.GetEntry(DatabaseEntryName)
                    ?? throw new InvalidDataException($"The archive '{archivePath}' has no database.");
                var copy = Path.Combine(_applicationPaths.DataPath, "restore.db");
                try
                {
                    await databaseEntry.ExtractToFileAsync(copy, overwrite: true).ConfigureAwait(false);
                    _database.RestoreCopy(copy);
                }
                finally
                {
                    File.Delete(copy);
                }
            }

            void CopyDirectory(string source, string target, string[]? exclude = null)
            {
                var fullSourcePath = NormalizePathSeparator(Path.GetFullPath(source) + Path.DirectorySeparatorChar);
                var fullTargetRoot = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
                var excludePaths = exclude?.Select(e => $"{source}/{e}/").ToArray();
                foreach (var item in zipArchive.Entries)
                {
                    var sourcePath = NormalizePathSeparator(Path.GetFullPath(item.FullName));
                    var targetPath = Path.GetFullPath(Path.Combine(target, Path.GetRelativePath(source, item.FullName)));

                    if (excludePaths is not null && excludePaths.Any(e => item.FullName.StartsWith(e, StringComparison.Ordinal)))
                    {
                        continue;
                    }

                    if (!sourcePath.StartsWith(fullSourcePath, StringComparison.Ordinal)
                        || !targetPath.StartsWith(fullTargetRoot, StringComparison.Ordinal)
                        || Path.EndsInDirectorySeparator(item.FullName))
                    {
                        continue;
                    }

                    // Containment above is lexical. Proving that no component of the destination is a
                    // link is what stops an entry that is spelled inside a managed root from being
                    // written outside every root the server owns.
                    if (!ManagedPathBoundary.TryPrepareWriteTarget(target, targetPath, out var writeTarget))
                    {
                        _logger.LogWarning("Skipped restoring an archive entry whose destination does not resolve inside the managed root without traversing a link");
                        continue;
                    }

                    _logger.LogInformation("Restore and override {File}", writeTarget);

                    item.ExtractToFile(writeTarget, overwrite: true);
                }
            }

            CopyDirectory("Config", _applicationPaths.ConfigurationDirectoryPath);
            CopyDirectory("Data", _applicationPaths.DataPath, exclude: ["metadata", "metadata-default"]);
            CopyDirectory("Root", _applicationPaths.RootFolderPath);
            CopyDirectory("Data/metadata", _applicationPaths.InternalMetadataPath);
            CopyDirectory("Data/metadata-default", _applicationPaths.DefaultInternalMetadataPath);

            _logger.LogInformation("Restored Tesserafin system from {Date}", manifest.DateCreated);
        }
    }

    /// <summary>
    /// Explains why this server cannot restore an archive.
    /// </summary>
    /// <param name="manifest">The manifest of the archive.</param>
    /// <returns>The reason, or <c>null</c> when it can.</returns>
    private string? GetRefusal(BackupManifest manifest)
    {
        if (manifest.ServerVersion > _applicationHost.ApplicationVersion)
        {
            return $"it comes from Tesserafin {manifest.ServerVersion}, which is newer than this server.";
        }

        if (manifest.BackupEngineVersion != _backupEngineVersion)
        {
            return $"this server cannot read its format. Restore it with Tesserafin {manifest.ServerVersion}, which made it, then update.";
        }

        // Two builds of one version can have different schemas. An older schema is fine: the migrations follow.
        if (manifest.LastMigration is not null)
        {
            using var context = _contexts.CreateDbContext();
            if (!context.Database.GetMigrations().Contains(manifest.LastMigration, StringComparer.Ordinal))
            {
                return $"its database is newer than this server (it has the migration {manifest.LastMigration}).";
            }
        }

        return null;
    }

    /// <inheritdoc/>
    public async Task<BackupManifestDto> CreateBackupAsync(BackupOptionsDto backupOptions)
    {
        // A scan changes the database and the files of the server together: the backup would hold half of its work.
        if (_scans.IsScanRunning)
        {
            _logger.LogWarning("Cannot create a backup while a library scan is running.");
            throw new InvalidOperationException("Cannot create a backup while a library scan is running. Please try again once the scan has finished.");
        }

        var manifest = new BackupManifest()
        {
            DateCreated = DateTime.UtcNow,
            ServerVersion = _applicationHost.ApplicationVersion,
            BackupEngineVersion = _backupEngineVersion,
            Options = Map(backupOptions)
        };

        var backupFolder = Path.Combine(_applicationPaths.BackupPath);

        if (!Directory.Exists(backupFolder))
        {
            Directory.CreateDirectory(backupFolder);
        }

        var backupStorageSpace = StorageHelper.GetFreeSpaceOf(_applicationPaths.BackupPath);

        if (backupStorageSpace.FreeSpace < RequiredFreeSpace)
        {
            throw new InvalidOperationException($"The backup directory '{backupStorageSpace.Path}' does not have at least '{StorageHelper.HumanizeStorageSize(RequiredFreeSpace)}' free space. Cannot create backup.");
        }

        var backupPath = Path.Combine(backupFolder, $"tesserafin-backup-{manifest.DateCreated.ToLocalTime():yyyyMMddHHmmss}.zip");

        try
        {
            _logger.LogInformation("Attempting to create a new backup at {BackupPath}", backupPath);
            var fileStream = File.OpenWrite(backupPath);
            await using (fileStream.ConfigureAwait(false))
            using (var zipArchive = new ZipArchive(fileStream, ZipArchiveMode.Create, false))
            {
                _logger.LogInformation("Starting backup process");
                if (backupOptions.Database)
                {
                    _logger.LogInformation("Backup of the database");
                    var context = await _contexts.CreateDbContextAsync().ConfigureAwait(false);
                    await using (context.ConfigureAwait(false))
                    {
                        manifest.LastMigration = (await context.Database.GetAppliedMigrationsAsync().ConfigureAwait(false)).Last();
                    }

                    var copy = _database.SaveCopy();
                    try
                    {
                        await zipArchive.CreateEntryFromFileAsync(copy, DatabaseEntryName).ConfigureAwait(false);
                    }
                    finally
                    {
                        File.Delete(copy);
                    }
                }

                _logger.LogInformation("Backup of folder {Table}", _applicationPaths.ConfigurationDirectoryPath);
                foreach (var item in Directory.EnumerateFiles(_applicationPaths.ConfigurationDirectoryPath, "*.xml", SearchOption.TopDirectoryOnly)
                             .Union(Directory.EnumerateFiles(_applicationPaths.ConfigurationDirectoryPath, "*.json", SearchOption.TopDirectoryOnly)))
                {
                    await zipArchive.CreateEntryFromFileAsync(item, NormalizePathSeparator(Path.Combine("Config", Path.GetFileName(item)))).ConfigureAwait(false);
                }

                void CopyDirectory(string source, string target, string filter = "*")
                {
                    if (!Directory.Exists(source))
                    {
                        return;
                    }

                    _logger.LogInformation("Backup of folder {Table}", source);

                    foreach (var item in Directory.EnumerateFiles(source, filter, SearchOption.AllDirectories))
                    {
                        // TODO: @bond make async
                        zipArchive.CreateEntryFromFile(item, NormalizePathSeparator(Path.Combine(target, Path.GetRelativePath(source, item))));
                    }
                }

                CopyDirectory(Path.Combine(_applicationPaths.ConfigurationDirectoryPath, "users"), Path.Combine("Config", "users"));
                CopyDirectory(Path.Combine(_applicationPaths.ConfigurationDirectoryPath, "ScheduledTasks"), Path.Combine("Config", "ScheduledTasks"));
                CopyDirectory(Path.Combine(_applicationPaths.RootFolderPath), "Root");
                CopyDirectory(Path.Combine(_applicationPaths.DataPath, "collections"), Path.Combine("Data", "collections"));
                CopyDirectory(Path.Combine(_applicationPaths.DataPath, "playlists"), Path.Combine("Data", "playlists"));
                CopyDirectory(Path.Combine(_applicationPaths.DataPath, "ScheduledTasks"), Path.Combine("Data", "ScheduledTasks"));
                if (backupOptions.Subtitles)
                {
                    CopyDirectory(Path.Combine(_applicationPaths.DataPath, "subtitles"), Path.Combine("Data", "subtitles"));
                }

                if (backupOptions.Trickplay)
                {
                    CopyDirectory(Path.Combine(_applicationPaths.DataPath, "trickplay"), Path.Combine("Data", "trickplay"));
                }

                if (backupOptions.Metadata)
                {
                    CopyDirectory(Path.Combine(_applicationPaths.InternalMetadataPath), Path.Combine("Data", "metadata"));

                    // If a custom metadata path is configured, the default location may still contain data.
                    if (!string.Equals(
                            Path.GetFullPath(_applicationPaths.DefaultInternalMetadataPath),
                            Path.GetFullPath(_applicationPaths.InternalMetadataPath),
                            StringComparison.OrdinalIgnoreCase))
                    {
                        CopyDirectory(Path.Combine(_applicationPaths.DefaultInternalMetadataPath), Path.Combine("Data", "metadata-default"));
                    }
                }

                var manifestStream = await zipArchive.CreateEntry(ManifestEntryName).OpenAsync().ConfigureAwait(false);
                await using (manifestStream.ConfigureAwait(false))
                {
                    await JsonSerializer.SerializeAsync(manifestStream, manifest).ConfigureAwait(false);
                }
            }

            _logger.LogInformation("Backup created");
            return Map(manifest, backupPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create backup, removing {BackupPath}", backupPath);
            try
            {
                if (File.Exists(backupPath))
                {
                    File.Delete(backupPath);
                }
            }
            catch (Exception innerEx)
            {
                _logger.LogWarning(innerEx, "Unable to remove failed backup");
            }

            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<BackupManifestDto?> GetBackupManifest(string archivePath)
    {
        if (!ManagedPathBoundary.TryResolveContainedFile(_applicationPaths.BackupPath, archivePath, out var resolvedArchivePath))
        {
            return null;
        }

        BackupManifest? manifest;
        try
        {
            manifest = await GetManifest(resolvedArchivePath).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Tried to load manifest from archive {Path} but failed", resolvedArchivePath.ToSingleLogLine());
            return null;
        }

        if (manifest is null)
        {
            return null;
        }

        return Map(manifest, resolvedArchivePath);
    }

    /// <inheritdoc/>
    public async Task<BackupManifestDto[]> EnumerateBackups()
    {
        if (!Directory.Exists(_applicationPaths.BackupPath))
        {
            return [];
        }

        var archives = Directory.EnumerateFiles(_applicationPaths.BackupPath, "*.zip");
        var manifests = new List<BackupManifestDto>();
        foreach (var item in archives)
        {
            // Enumeration is a second entry into the same read sink and never passes through the
            // controller, so it is gated separately: a link planted in the backup directory is
            // listed by EnumerateFiles but must not be opened.
            if (!ManagedPathBoundary.TryResolveContainedFile(_applicationPaths.BackupPath, item, out var resolvedItem))
            {
                _logger.LogWarning("Skipped a backup directory entry that does not resolve to an ordinary file inside the managed root");
                continue;
            }

            try
            {
                var manifest = await GetManifest(resolvedItem).ConfigureAwait(false);

                if (manifest is null)
                {
                    continue;
                }

                manifests.Add(Map(manifest, resolvedItem));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Tried to load manifest from archive {Path} but failed", item);
            }
        }

        return manifests.ToArray();
    }

    private async ValueTask<BackupManifest?> GetManifest(string archivePath)
    {
        var archiveStream = File.OpenRead(archivePath);
        await using (archiveStream.ConfigureAwait(false))
        {
            using var zipStream = new ZipArchive(archiveStream, ZipArchiveMode.Read);
            var manifestEntry = zipStream.GetEntry(ManifestEntryName);
            if (manifestEntry is null)
            {
                return null;
            }

            var manifestStream = await manifestEntry.OpenAsync().ConfigureAwait(false);
            await using (manifestStream.ConfigureAwait(false))
            {
                var manifest = await JsonSerializer.DeserializeAsync<BackupManifest>(manifestStream, _serializerSettings).ConfigureAwait(false);
                if (manifest is not null && GetRefusal(manifest) is { } refusal)
                {
                    _logger.LogWarning("The backup of {Date} cannot be restored: {Reason}", manifest.DateCreated, refusal);
                    return null;
                }

                return manifest;
            }
        }
    }

    private static BackupManifestDto Map(BackupManifest manifest, string path)
    {
        return new BackupManifestDto()
        {
            BackupEngineVersion = manifest.BackupEngineVersion,
            DateCreated = manifest.DateCreated,
            ServerVersion = manifest.ServerVersion,
            Path = path,
            Options = Map(manifest.Options)
        };
    }

    private static BackupOptionsDto Map(BackupOptions options)
    {
        return new BackupOptionsDto()
        {
            Metadata = options.Metadata,
            Subtitles = options.Subtitles,
            Trickplay = options.Trickplay,
            Database = options.Database
        };
    }

    private static BackupOptions Map(BackupOptionsDto options)
    {
        return new BackupOptions()
        {
            Metadata = options.Metadata,
            Subtitles = options.Subtitles,
            Trickplay = options.Trickplay,
            Database = options.Database
        };
    }

    /// <summary>
    /// Windows is able to handle '/' as a path seperator in zip files
    /// but linux isn't able to handle '\' as a path seperator in zip files,
    /// So normalize to '/'.
    /// </summary>
    /// <param name="path">The path to normalize.</param>
    /// <returns>The normalized path. </returns>
    private static string NormalizePathSeparator(string path)
        => path.Replace('\\', '/');
}
