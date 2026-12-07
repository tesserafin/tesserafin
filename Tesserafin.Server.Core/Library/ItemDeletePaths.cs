using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Model.IO;

namespace Tesserafin.Server.Core.Library;

/// <summary>
/// Decides which source paths a deletion removes for an item. The first path is the one the deletion
/// requires; the others are best-effort sidecars.
/// </summary>
internal static class ItemDeletePaths
{
    private static readonly string[] _sidecarExtensions =
    [
        .. BaseItem.SupportedImageExtensions,
        ".nfo",
        ".xml",
        ".srt",
        ".vtt",
        ".sub",
        ".sup",
        ".idx",
        ".txt",
        ".edl",
        ".bif",
        ".smi",
        ".ttml",
        ".lrc",
        ".elrc"
    ];

    /// <summary>Gets the source paths to delete for an item, the required path first.</summary>
    /// <param name="item">The item being deleted.</param>
    /// <param name="fileSystem">The file system used to describe the item path and list its sidecars.</param>
    /// <returns>The paths to delete.</returns>
    public static IEnumerable<FileSystemMetadata> Resolve(BaseItem item, IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(fileSystem);

        switch (item)
        {
            // An episode never takes its containing folder with it: a season folder holds its siblings.
            case Episode episode:
                return new[] { new FileSystemMetadata { FullName = episode.Path, IsDirectory = episode.IsFolder } }
                    .Concat(GetSidecars(episode, fileSystem));
            // A video alone in its folder owns that folder.
            case Video { IsInMixedFolder: false } video:
                return [new FileSystemMetadata { FullName = video.ContainingFolderPath, IsDirectory = true }];
            default:
                return new[] { fileSystem.GetFileSystemInfo(item.Path) }.Concat(GetSidecars(item, fileSystem));
        }
    }

    /// <summary>Gets the files next to an item in a mixed folder that share its file name prefix.</summary>
    private static List<FileSystemMetadata> GetSidecars(BaseItem item, IFileSystem fileSystem)
    {
        if (item.IsFolder || !item.IsInMixedFolder)
        {
            return [];
        }

        var directory = Path.GetDirectoryName(item.Path);
        if (string.IsNullOrEmpty(directory))
        {
            return [];
        }

        var filename = Path.GetFileNameWithoutExtension(item.Path);

        return fileSystem.GetFiles(directory, _sidecarExtensions, false, false)
            .Where(i => Path.GetFileNameWithoutExtension(i.FullName).StartsWith(filename, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }
}
