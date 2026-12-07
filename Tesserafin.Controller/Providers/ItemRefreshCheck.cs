using System;
using System.Linq;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.IO;
using Tesserafin.Model.IO;

namespace Tesserafin.Controller.Providers;

/// <summary>
/// Decides whether an item needs a metadata refresh because something outside the catalogue changed:
/// its file, the folder it is stored under, its children's run time, or a library's locations.
/// </summary>
public static class ItemRefreshCheck
{
    /// <summary>Gets whether the item needs a metadata refresh.</summary>
    /// <param name="item">The item.</param>
    /// <param name="services">The file system, application paths and logger of the refresh.</param>
    /// <returns><c>true</c> if the item needs a refresh.</returns>
    public static bool RequiresRefresh(BaseItem item, MetadataRefreshServices services)
    {
        ArgumentNullException.ThrowIfNull(item);

        // A by-name item whose store folder moved is refreshed to take its new path.
        var rebasedPath = GetRebasedByNamePath(item, services.FileSystem, services.ApplicationPaths);
        if (rebasedPath is not null && !string.Equals(item.Path, rebasedPath, StringComparison.Ordinal))
        {
            services.Logger.LogDebug("{Type} path has changed from {OldPath} to {NewPath}", item.GetType().Name, item.Path, rebasedPath);
            return true;
        }

        var changed = HasFileChanged(item, services.FileSystem);

        // A folder that totals its children's run time and has none yet still has to compute it.
        if (item is Folder { SupportsCumulativeRunTimeTicks: true, RunTimeTicks: null })
        {
            changed = true;
        }

        if (item is AggregateFolder aggregate)
        {
            changed = changed || aggregate.PhysicalLocationsChanged || HavePhysicalLocationsChanged(aggregate, services);
        }

        return changed;
    }

    /// <summary>
    /// Gets the path a by-name item (genre, music genre, by-name artist, studio, person, year) has under
    /// its current store folder, keeping its folder name.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="fileSystem">The file system.</param>
    /// <param name="applicationPaths">The application paths holding the store folders.</param>
    /// <returns>The path; <c>null</c> when the item is not stored by name.</returns>
    public static string? GetRebasedByNamePath(BaseItem item, IFileSystem fileSystem, IServerApplicationPaths? applicationPaths)
    {
        ArgumentNullException.ThrowIfNull(item);

        // Only by-name items read the store folders: other items need no application paths.
        var root = item switch
        {
            Genre => applicationPaths?.GenrePath,
            MusicGenre => applicationPaths?.MusicGenrePath,
            MusicArtist { IsAccessedByName: true } => applicationPaths?.ArtistsPath,
            Studio => applicationPaths?.StudioPath,
            Person => applicationPaths?.PeoplePath,
            Year => applicationPaths?.YearPath,
            _ => null
        };

        return root is null
            ? null
            : Genre.GetPath(System.IO.Path.GetFileName(item.Path), fileSystem, root, normalizeName: false);
    }

    private static bool HasFileChanged(BaseItem item, IFileSystem fileSystem)
    {
        if (string.IsNullOrEmpty(item.Path) || item.DateModified == DateTime.MinValue)
        {
            return false;
        }

        var info = fileSystem.GetFileSystemInfo(item.Path);

        return info.Exists && item.HasChanged(info.LastWriteTimeUtc);
    }

    private static bool HavePhysicalLocationsChanged(AggregateFolder aggregate, MetadataRefreshServices services)
    {
        var locations = aggregate.PhysicalLocations;

        aggregate.ClearCache();
        var directory = services.FileSystem.GetDirectoryInfo(aggregate.ContainingFolderPath);
        var (_, newLocations) = FileData.ReadLibraryDirectory(directory, new DirectoryService(services.FileSystem), services.FileSystem, services.ApplicationPaths, services.Logger, physicalRoot: true);
        if (newLocations.SequenceEqual(locations))
        {
            return false;
        }

        aggregate.PhysicalLocationsChanged = true;
        return true;
    }
}
