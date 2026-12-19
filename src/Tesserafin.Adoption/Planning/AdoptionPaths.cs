using System;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.Controller.Adoption;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Planning;

/// <summary>
/// Path canonicalisation and folder-prefix mapping, ported unchanged from the #326 dry run.
/// </summary>
internal static class AdoptionPaths
{
    /// <summary>
    /// Returns the canonical form of an absolute path, or <c>null</c> when it is not a safe absolute path.
    /// Windows paths use forward slashes; a trailing slash is removed; <c>.</c> and <c>..</c> segments are refused.
    /// </summary>
    /// <param name="value">The path.</param>
    /// <returns>The canonical path, or <c>null</c>.</returns>
    public static string? Canonical(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Any(char.IsControl))
        {
            return null;
        }

        var windows = IsWindowsDrivePath(value) || value.StartsWith(@"\\", StringComparison.Ordinal);
        var path = windows ? value.Replace('\\', '/') : value;
        if (!path.StartsWith('/') && !IsWindowsDrivePath(path))
        {
            return null;
        }

        if (path.Split('/').Any(segment => segment is "." or ".."))
        {
            return null;
        }

        var trimmed = path.TrimEnd('/');
        return trimmed.Length == 0 ? "/" : trimmed;
    }

    /// <summary>
    /// Validates folder prefixes and orders them longest first, so the most specific prefix wins.
    /// </summary>
    /// <param name="paths">The prefixes.</param>
    /// <returns>The canonical pairs, longest source first.</returns>
    /// <exception cref="AdoptionRequestException">A prefix is not a safe absolute path, or a source prefix repeats.</exception>
    public static IReadOnlyList<(string Source, string Target)> ValidatePrefixes(IReadOnlyList<AdoptionPathMappingDto> paths)
    {
        if (paths.Count > 256)
        {
            throw new AdoptionRequestException("mapping-path-limit");
        }

        var pairs = new List<(string Source, string Target)>(paths.Count);
        foreach (var pair in paths)
        {
            var source = Canonical(pair.Source);
            var target = Canonical(pair.Target);
            if (source is null || target is null)
            {
                throw new AdoptionRequestException("mapping-path-invalid");
            }

            pairs.Add((source, target));
        }

        if (pairs.Select(p => p.Source).Distinct(StringComparer.Ordinal).Count() != pairs.Count)
        {
            throw new AdoptionRequestException("mapping-path-duplicate-source");
        }

        return pairs.OrderByDescending(p => p.Source.Length).ThenBy(p => p.Source, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Maps a source path through the first (longest) matching prefix. An unmatched path is returned unchanged.
    /// </summary>
    /// <param name="value">The source path.</param>
    /// <param name="prefixes">The prefixes, longest first.</param>
    /// <returns>The mapped canonical path, or <c>null</c> when the path is not a safe absolute path.</returns>
    public static string? Remap(string? value, IReadOnlyList<(string Source, string Target)> prefixes)
    {
        var path = Canonical(value);
        if (path is null)
        {
            return null;
        }

        foreach (var (source, target) in prefixes)
        {
            var root = source.TrimEnd('/');
            if (string.Equals(path, source, StringComparison.Ordinal) || path.StartsWith(root + "/", StringComparison.Ordinal))
            {
                return target.TrimEnd('/') + path[root.Length..];
            }
        }

        return path;
    }

    private static bool IsWindowsDrivePath(string value)
        => value.Length >= 3 && char.IsAsciiLetter(value[0]) && value[1] == ':' && (value[2] == '\\' || value[2] == '/');
}
