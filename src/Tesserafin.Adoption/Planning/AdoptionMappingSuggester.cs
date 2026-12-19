using System;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.Adoption.Jellyfin;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Planning;

/// <summary>
/// Suggests a mapping. A suggestion is never applied: the administrator confirms or edits it.
/// </summary>
internal static class AdoptionMappingSuggester
{
    /// <summary>
    /// The most source files sampled per Jellyfin library folder.
    /// </summary>
    public const int SamplesPerLocation = 200;

    /// <summary>
    /// Suggests a mapping.
    /// </summary>
    /// <param name="capture">The capture.</param>
    /// <param name="targetItems">Every Tesserafin movie, episode and audio track.</param>
    /// <param name="targetUsers">The current Tesserafin accounts.</param>
    /// <returns>The suggested mapping.</returns>
    public static AdoptionMappingDto Suggest(JellyfinCapture capture, IReadOnlyList<TargetItem> targetItems, IReadOnlyList<TargetUser> targetUsers)
        => new() { Users = SuggestUsers(capture, targetUsers), Paths = SuggestPaths(capture, targetItems) };

    /// <summary>
    /// Maps each Jellyfin account to the Tesserafin account of the same name (case-insensitive),
    /// when there is exactly one and it is not taken; otherwise proposes creating it.
    /// </summary>
    /// <param name="capture">The capture.</param>
    /// <param name="targetUsers">The current Tesserafin accounts.</param>
    /// <returns>One entry per Jellyfin account.</returns>
    internal static IReadOnlyList<AdoptionUserMappingDto> SuggestUsers(JellyfinCapture capture, IReadOnlyList<TargetUser> targetUsers)
    {
        var taken = new HashSet<Guid>();
        var result = new List<AdoptionUserMappingDto>();
        foreach (var user in capture.Users.OrderBy(u => u.Id, StringComparer.Ordinal))
        {
            var same = targetUsers.Where(t => string.Equals(t.Name, user.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (same.Count == 1 && taken.Add(same[0].Id))
            {
                result.Add(new AdoptionUserMappingDto { SourceUserId = user.Id, Action = AdoptionUserAction.Map, TargetUserId = same[0].Id });
            }
            else
            {
                result.Add(new AdoptionUserMappingDto { SourceUserId = user.Id, Action = AdoptionUserAction.Create, NewAccountName = user.Name });
            }
        }

        return result;
    }

    /// <summary>
    /// Finds, for each Jellyfin library folder, the folder prefix pair that explains the most
    /// sampled files: a Jellyfin file and a Tesserafin file of the same kind and name share their
    /// longest path suffix, and what precedes the suffix on each side is a prefix pair. Identity
    /// pairs are omitted, since an unmapped path is compared unchanged.
    /// </summary>
    /// <param name="capture">The capture.</param>
    /// <param name="targetItems">Every Tesserafin movie, episode and audio track.</param>
    /// <returns>The suggested prefixes.</returns>
    internal static IReadOnlyList<AdoptionPathMappingDto> SuggestPaths(JellyfinCapture capture, IReadOnlyList<TargetItem> targetItems)
    {
        var targetsByFile = new Dictionary<(string Type, string File), List<string[]>>();
        foreach (var item in targetItems)
        {
            var path = AdoptionPaths.Canonical(item.Path);
            if (path is null)
            {
                continue;
            }

            var segments = path.Split('/');
            var key = (item.Type, segments[^1]);
            if (!targetsByFile.TryGetValue(key, out var list))
            {
                targetsByFile[key] = list = [];
            }

            list.Add(segments);
        }

        var sourcePaths = capture.Items
            .Select(i => (i.Type, Path: AdoptionPaths.Canonical(i.Path)))
            .Where(p => p.Path is not null)
            .OrderBy(p => p.Path, StringComparer.Ordinal)
            .ToList();

        var suggestions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var location in capture.Libraries.SelectMany(l => l.Locations).Select(AdoptionPaths.Canonical).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var root = location.TrimEnd('/') + "/";
            var votes = new Dictionary<(string Source, string Target), int>();
            foreach (var (type, path) in sourcePaths.Where(p => p.Path!.StartsWith(root, StringComparison.Ordinal)).Take(SamplesPerLocation))
            {
                var segments = path!.Split('/');
                if (!targetsByFile.TryGetValue((type, segments[^1]), out var candidates) || candidates.Count != 1)
                {
                    // A file name shared by several Tesserafin files says nothing reliable.
                    continue;
                }

                var target = candidates[0];

                // Never climb above the library folder: the pair should describe that folder or
                // a folder below it, not a parent that also holds unrelated libraries.
                var maxCommon = segments.Length - location.Split('/').Length;
                var common = 0;
                while (common < maxCommon && common < target.Length - 1
                    && string.Equals(segments[^(common + 1)], target[^(common + 1)], StringComparison.Ordinal))
                {
                    common++;
                }

                if (common == 0)
                {
                    continue;
                }

                var sourcePrefix = string.Join('/', segments[..^common]);
                var targetPrefix = string.Join('/', target[..^common]);

                var pair = (AdoptionPaths.Canonical(sourcePrefix) ?? "/", AdoptionPaths.Canonical(targetPrefix) ?? "/");
                votes[pair] = votes.GetValueOrDefault(pair) + 1;
            }

            if (votes.Count == 0)
            {
                continue;
            }

            var best = votes.OrderByDescending(v => v.Value).ThenBy(v => v.Key.Source, StringComparer.Ordinal).ThenBy(v => v.Key.Target, StringComparer.Ordinal).First().Key;
            if (!string.Equals(best.Source, best.Target, StringComparison.Ordinal))
            {
                suggestions.TryAdd(best.Source, best.Target);
            }
        }

        return suggestions
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new AdoptionPathMappingDto { Source = p.Key, Target = p.Value })
            .ToList();
    }
}
