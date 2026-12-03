using System;
using System.Collections.Generic;
using System.IO;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.Entities;

/// <summary>
/// Formats the visible labels of the media versions offered by an item.
/// </summary>
internal static class MediaSourceName
{
    private static readonly char[] VersionDelimiters = ['-', '_', '.'];

    internal static string GetName(BaseItem owner, BaseItem item, string? commonPrefix = null)
    {
        var terms = new List<string>();

        var path = item.Path;
        if (item.IsFileProtocol && !string.IsNullOrEmpty(path))
        {
            var displayName = Path.GetFileNameWithoutExtension(path);

            // Prefer the suffix that differs from the other versions: strip the prefix shared by
            // all sibling files. This works regardless of folder layout, so it also labels episode
            // versions that share a season folder (e.g. "Greyscale" instead of the full
            // "Show - S01E02 - Title - Greyscale"). The prefix is already retreated to a delimiter
            // boundary (see GetCommonVersionPrefix).
            if (!string.IsNullOrEmpty(commonPrefix)
                && displayName.Length > commonPrefix.Length
                && displayName.StartsWith(commonPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var name = displayName.AsSpan(commonPrefix.Length).TrimStart([' ', .. VersionDelimiters]);
                if (!name.IsWhiteSpace())
                {
                    terms.Add(name.ToString());
                }
            }

            // Fall back to the containing folder name (the common layout for movie versions, and
            // the path taken when no common prefix could be derived).
            if (terms.Count == 0 && owner.HasLocalAlternateVersions)
            {
                var containingFolderName = Path.GetFileName(owner.ContainingFolderPath);
                if (displayName.Length > containingFolderName.Length && displayName.StartsWith(containingFolderName, StringComparison.OrdinalIgnoreCase))
                {
                    var name = displayName.AsSpan(containingFolderName.Length).TrimStart([' ', .. VersionDelimiters]);
                    if (!name.IsWhiteSpace())
                    {
                        terms.Add(name.ToString());
                    }
                }
            }

            if (terms.Count == 0)
            {
                terms.Add(displayName);
            }
        }

        if (terms.Count == 0)
        {
            terms.Add(item.Name);
        }

        if (item is Video video)
        {
            if (video.Video3DFormat.HasValue)
            {
                terms.Add("3D");
            }

            if (video.VideoType == VideoType.BluRay)
            {
                terms.Add("Bluray");
            }
            else if (video.VideoType == VideoType.Dvd)
            {
                terms.Add("DVD");
            }
            else if (video.VideoType == VideoType.Iso)
            {
                if (video.IsoType.HasValue)
                {
                    if (video.IsoType.Value == IsoType.BluRay)
                    {
                        terms.Add("Bluray");
                    }
                    else if (video.IsoType.Value == IsoType.Dvd)
                    {
                        terms.Add("DVD");
                    }
                }
                else
                {
                    terms.Add("ISO");
                }
            }
        }

        return string.Join('/', terms);
    }

    /// <summary>
    /// Derives the prefix shared by the supplied media source items' file names, used to strip the
    /// common part and surface a short version label per source. Returns null when there are fewer
    /// than two file-based sources, since there is nothing to differentiate.
    /// </summary>
    /// <param name="items">The media source items.</param>
    /// <returns>The shared prefix, or null when no useful prefix exists.</returns>
    internal static string? GetCommonNamePrefix(IReadOnlyList<(BaseItem Item, MediaSourceType MediaSourceType)> items)
    {
        var fileNames = new List<string>();
        foreach (var (item, _) in items)
        {
            if (item.IsFileProtocol && !string.IsNullOrEmpty(item.Path))
            {
                fileNames.Add(Path.GetFileNameWithoutExtension(item.Path));
            }
        }

        if (fileNames.Count < 2)
        {
            return null;
        }

        var prefix = GetCommonVersionPrefix(fileNames);
        return string.IsNullOrEmpty(prefix) ? null : prefix;
    }

    /// <summary>
    /// Computes the case-insensitive longest common prefix of the supplied version file names,
    /// retreated to the last delimiter boundary. Retreating keeps the differing suffix intact:
    /// it avoids slicing through a word every version shares (e.g. "Grey" in "Greyscale" and
    /// "Greyish") while still trimming the common part when every version is suffixed (e.g.
    /// "- Greyscale" / "- Colorized"). It prefers a structural delimiter ('-', '_', '.') so a
    /// token shared by the descriptors but separated only by spaces (e.g. a common "2160p ") is
    /// kept in the label, falling back to a space only when no structural delimiter is shared. The
    /// separators mirror the version delimiters recognised by the naming layer (Tesserafin.Naming
    /// VideoFlagDelimiters).
    /// </summary>
    /// <param name="fileNames">The version file names without extension; must contain at least one entry.</param>
    /// <returns>The shared prefix retreated to a separator boundary, or an empty string when none is shared.</returns>
    internal static string GetCommonVersionPrefix(IReadOnlyList<string> fileNames)
    {
        var prefix = fileNames[0];
        for (var i = 1; i < fileNames.Count && prefix.Length > 0; i++)
        {
            var name = fileNames[i];
            var length = Math.Min(prefix.Length, name.Length);
            var common = 0;
            while (common < length && char.ToUpperInvariant(prefix[common]) == char.ToUpperInvariant(name[common]))
            {
                common++;
            }

            prefix = prefix[..common];
        }

        // If the common prefix is itself a whole file name then one version is unlabelled (the
        // base name); the boundary already sits at the end of that name, so don't retreat into it.
        var prefixIsWholeName = false;
        for (var i = 0; i < fileNames.Count; i++)
        {
            if (fileNames[i].Length == prefix.Length)
            {
                prefixIsWholeName = true;
                break;
            }
        }

        if (!prefixIsWholeName)
        {
            // Retreat to the last structural delimiter ('-', '_', '.').
            var cut = prefix.Length;
            while (cut > 0 && Array.IndexOf(VersionDelimiters, prefix[cut - 1]) < 0)
            {
                cut--;
            }

            if (cut == 0)
            {
                cut = prefix.Length;
                while (cut > 0 && prefix[cut - 1] != ' ')
                {
                    cut--;
                }
            }

            prefix = prefix[..cut];
        }

        return prefix;
    }
}
