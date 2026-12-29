using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Providers;
using Tesserafin.Controller.Setup;
using Tesserafin.Model.Entities;
using Tesserafin.Server.Implementations.FullSystemBackup;
using Tesserafin.Server.Implementations.StorageHelpers;

namespace Tesserafin.Server.Core.Setup;

/// <summary>
/// Checks what a server needs to work.
/// </summary>
/// <param name="libraries">Gives the libraries.</param>
/// <param name="providers">Holds the stored keys.</param>
/// <param name="tmdb">Checks the key of TMDb.</param>
/// <param name="encoder">Tried the hardware when the server started.</param>
/// <param name="paths">The folders of the server.</param>
public sealed class SetupCheck(
    ILibraryStructureReader libraries,
    IMetadataProviderSettings providers,
    ITmdbKeyCheck tmdb,
    IMediaEncoder encoder,
    IApplicationPaths paths) : ISetupCheck
{
    /// <inheritdoc />
    public async Task<SetupReport> RunAsync(CancellationToken cancellationToken)
    {
        var folders = libraries.GetVirtualFolders()
            .SelectMany(library => library.Locations.Select(path => new LibraryFolderReport(library.Name, path, StateOf(path))))
            .ToArray();
        var posters = await tmdb.CheckAsync(providers.Current.Tmdb.ApiKey, cancellationToken).ConfigureAwait(false);

        return new SetupReport(folders, posters, GetVideoConversion(), new BackupReport(paths.BackupPath, GetBackupState()));
    }

    private static LibraryFolderState StateOf(string path)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(path).Any() ? LibraryFolderState.Readable : LibraryFolderState.Empty;
        }
        catch (DirectoryNotFoundException)
        {
            return LibraryFolderState.Missing;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return LibraryFolderState.Unreadable;
        }
    }

    private VideoConversionReport GetVideoConversion()
    {
        if (encoder.HardwareSelection is not { } selection)
        {
            return new VideoConversionReport(HardwareAccelerationType.none, null, []);
        }

        // One hardware can be tried with several drivers: the one in use did not fail.
        IReadOnlyList<HardwareAccelerationType> failed = [.. selection.ProbeAttempts.Where(i => !i.Outcome.Succeeded && i.Backend != selection.Backend).Select(i => i.Backend).Distinct()];
        return new VideoConversionReport(selection.Backend, selection.Reason, failed);
    }

    private BackupFolderState GetBackupState()
    {
        try
        {
            Directory.CreateDirectory(paths.BackupPath);
            var file = Path.Combine(paths.BackupPath, Path.GetRandomFileName());
            using (new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return BackupFolderState.NotWritable;
        }

        return StorageHelper.GetFreeSpaceOf(paths.BackupPath).FreeSpace < BackupService.RequiredFreeSpace
            ? BackupFolderState.TooLittleSpace
            : BackupFolderState.Ready;
    }
}
