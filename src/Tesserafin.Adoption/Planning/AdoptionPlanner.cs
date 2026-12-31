using System;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.Adoption.Capture;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Planning;

/// <summary>
/// Builds a plan. Pure: the only Tesserafin read is through <see cref="ITargetStateSource"/>.
/// </summary>
/// <remarks>
/// The matching rules are those of the #326 dry run and the #331 prepare step, unchanged except:
/// the last played date is a fifth field (RFC-0010 §9.1), and runtimes may differ by up to
/// <see cref="RuntimeToleranceTicks"/>, because two servers probe the same file with different
/// FFmpeg builds. A resume position must still be before the Tesserafin runtime.
/// </remarks>
internal static class AdoptionPlanner
{
    /// <summary>
    /// The largest runtime difference accepted between the source and Tesserafin for a resume position.
    /// </summary>
    public const long RuntimeToleranceTicks = TimeSpan.TicksPerSecond;

    private static readonly HashSet<string> _leafTypes = new(StringComparer.Ordinal) { "Movie", "Episode", "Audio" };

    /// <summary>
    /// Builds a plan.
    /// </summary>
    /// <param name="capture">The capture.</param>
    /// <param name="targetItems">Every Tesserafin movie, episode and audio track.</param>
    /// <param name="mapping">The validated mapping.</param>
    /// <param name="states">The Tesserafin state reader.</param>
    /// <returns>The plan.</returns>
    public static AdoptionPlan Build(
        SourceCapture capture,
        IReadOnlyList<TargetItem> targetItems,
        ValidatedMapping mapping,
        ITargetStateSource states)
    {
        var targetPaths = targetItems.Select(i => (i.Type, Path: AdoptionPaths.Canonical(i.Path))).Where(i => i.Path is not null).ToHashSet();
        var items = capture.Items.Select(i => PickVersion(i, targetPaths, mapping)).ToList();
        var sourceItems = items.ToDictionary(i => i.Id, StringComparer.Ordinal);

        var sourcePathCounts = new Dictionary<(string Type, string Path), int>();
        foreach (var item in items)
        {
            var path = AdoptionPaths.Remap(item.Path, mapping.Paths);
            if (_leafTypes.Contains(item.Type) && path is not null)
            {
                var key = (item.Type, path);
                sourcePathCounts[key] = sourcePathCounts.GetValueOrDefault(key) + 1;
            }
        }

        var targetById = new Dictionary<Guid, TargetItem>();
        var byPath = new Dictionary<(string Type, string Path), List<Guid>>();
        var byProvider = new Dictionary<(string Type, string Key, string Value), HashSet<Guid>>();
        foreach (var item in targetItems)
        {
            if (!_leafTypes.Contains(item.Type))
            {
                continue;
            }

            targetById[item.Id] = item;
            var path = AdoptionPaths.Canonical(item.Path);
            if (path is not null)
            {
                var key = (item.Type, path);
                if (!byPath.TryGetValue(key, out var list))
                {
                    byPath[key] = list = [];
                }

                list.Add(item.Id);
            }

            foreach (var provider in ProviderKeys(item.Type, item.ProviderIds))
            {
                if (!byProvider.TryGetValue(provider, out var set))
                {
                    byProvider[provider] = set = [];
                }

                set.Add(item.Id);
            }
        }

        var plan = new AdoptionPlan();
        foreach (var user in capture.Users.OrderBy(u => u.Id, StringComparer.Ordinal))
        {
            var entry = mapping.Users[user.Id];
            var pending = new List<AdoptionPlanRecordDto>();
            var userStates = capture.States.GetValueOrDefault(user.Id) ?? [];
            foreach (var captured in userStates.OrderBy(s => s.ItemId, StringComparer.Ordinal))
            {
                var source = sourceItems[captured.ItemId];
                var record = new AdoptionPlanRecordDto
                {
                    SourceUserId = user.Id,
                    SourceItemId = source.Id,
                    SourceItemName = source.Name,
                    SourceState = captured.State
                };
                plan.Records.Add(record);
                record.Status = Match(record, source, captured.State, entry.Action, mapping, sourcePathCounts, byPath, byProvider, targetById);
                if (record.Status == AdoptionRecordStatus.Import)
                {
                    // Matched; the final status depends on the current target state.
                    pending.Add(record);
                }
            }

            IReadOnlyDictionary<Guid, AdoptionUserStateDto> current = entry.Action == AdoptionUserAction.Map && pending.Count > 0
                ? states.GetStates(entry.TargetUserId!.Value, pending.Select(r => r.TargetItemId!.Value).ToList())
                : new Dictionary<Guid, AdoptionUserStateDto>();
            foreach (var record in pending)
            {
                var existing = current.GetValueOrDefault(record.TargetItemId!.Value);
                record.TargetState = existing;
                record.Status = Compare(record.SourceState!, existing);
            }
        }

        foreach (var record in plan.Records)
        {
            record.Category = AdoptionStatusCategories.Of(record.Status);
        }

        foreach (var user in capture.Users.OrderBy(u => u.Id, StringComparer.Ordinal))
        {
            var entry = mapping.Users[user.Id];
            var mine = plan.Records.Where(r => string.Equals(r.SourceUserId, user.Id, StringComparison.Ordinal)).ToList();
            plan.Accounts.Add(new AdoptionPlanAccountDto
            {
                SourceUserId = user.Id,
                SourceName = user.Name,
                Action = entry.Action,
                TargetUserId = entry.TargetUserId,
                NewAccountName = entry.NewAccountName,
                Import = mine.Count(r => r.Category == AdoptionRecordCategory.Import),
                Ignored = mine.Count(r => r.Category == AdoptionRecordCategory.Ignored),
                Conflict = mine.Count(r => r.Category == AdoptionRecordCategory.Conflict),
                Unmatched = mine.Count(r => r.Category == AdoptionRecordCategory.Unmatched)
            });
        }

        return plan;
    }

    /// <summary>
    /// Takes, of the files of a film, the one that is here.
    /// </summary>
    private static CapturedItem PickVersion(CapturedItem item, HashSet<(string Type, string? Path)> targetPaths, ValidatedMapping mapping)
    {
        bool IsHere(string? path) => targetPaths.Contains((item.Type, AdoptionPaths.Remap(path, mapping.Paths)));

        return item.OtherVersions is null || IsHere(item.Path) || item.OtherVersions.FirstOrDefault(version => IsHere(version.Path)) is not { } here
            ? item
            : item with { Path = here.Path, RunTimeTicks = here.RunTimeTicks };
    }

    private static AdoptionRecordStatus Match(
        AdoptionPlanRecordDto record,
        CapturedItem source,
        AdoptionUserStateDto state,
        AdoptionUserAction action,
        ValidatedMapping mapping,
        Dictionary<(string Type, string Path), int> sourcePathCounts,
        Dictionary<(string Type, string Path), List<Guid>> byPath,
        Dictionary<(string Type, string Key, string Value), HashSet<Guid>> byProvider,
        Dictionary<Guid, TargetItem> targetById)
    {
        if (action == AdoptionUserAction.Skip)
        {
            return AdoptionRecordStatus.UserSkipped;
        }

        if (state.PlayCount < 0 || state.PlaybackPositionTicks < 0)
        {
            return AdoptionRecordStatus.SourceStateUnknown;
        }

        if (state.IsEmpty)
        {
            return AdoptionRecordStatus.NoSourceState;
        }

        var path = AdoptionPaths.Remap(source.Path, mapping.Paths);
        record.MappedPath = path;
        if (!_leafTypes.Contains(source.Type) || path is null)
        {
            return AdoptionRecordStatus.UnsupportedItem;
        }

        if (sourcePathCounts.GetValueOrDefault((source.Type, path)) > 1)
        {
            return AdoptionRecordStatus.AmbiguousSourcePath;
        }

        var matches = byPath.GetValueOrDefault((source.Type, path)) ?? [];
        if (matches.Count != 1)
        {
            var candidates = ProviderKeys(source.Type, source.ProviderIds)
                .SelectMany(k => byProvider.GetValueOrDefault(k) ?? [])
                .Distinct()
                .Order()
                .ToList();
            if (matches.Count > 1)
            {
                return AdoptionRecordStatus.AmbiguousPath;
            }

            if (candidates.Count > 0)
            {
                record.CandidateItemIds = candidates;
                return AdoptionRecordStatus.ProviderReview;
            }

            return AdoptionRecordStatus.ItemUnmatched;
        }

        var target = targetById[matches[0]];
        record.TargetItemId = target.Id;

        // Metadata never overrides exact path identity silently.
        foreach (var (key, value) in source.ProviderIds)
        {
            var other = target.ProviderIds.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
            if (other is not null && !string.Equals(other, value, StringComparison.Ordinal))
            {
                return AdoptionRecordStatus.ProviderConflict;
            }
        }

        var ticks = state.PlaybackPositionTicks;
        if (ticks > 0)
        {
            if (target.RunTimeTicks is not > 0)
            {
                return AdoptionRecordStatus.ResumeRuntimeUnknown;
            }

            if (ticks >= target.RunTimeTicks
                || source.RunTimeTicks is null
                || Math.Abs(source.RunTimeTicks.Value - target.RunTimeTicks.Value) > RuntimeToleranceTicks)
            {
                return AdoptionRecordStatus.ResumeRuntimeConflict;
            }
        }

        return AdoptionRecordStatus.Import;
    }

    private static AdoptionRecordStatus Compare(AdoptionUserStateDto source, AdoptionUserStateDto? existing)
    {
        if (existing is null || existing.IsEmpty)
        {
            return AdoptionRecordStatus.Import;
        }

        if (existing == source)
        {
            return AdoptionRecordStatus.Unchanged;
        }

        // A target value that is set and differs from the source is a real conflict. A target
        // that only agrees, or is set where the source is not, is still never merged.
        var conflict = (existing.Played && existing.Played != source.Played)
            || (existing.PlayCount > 0 && existing.PlayCount != source.PlayCount)
            || (existing.IsFavorite && existing.IsFavorite != source.IsFavorite)
            || (existing.PlaybackPositionTicks > 0 && existing.PlaybackPositionTicks != source.PlaybackPositionTicks)
            || (existing.LastPlayedDate is not null && existing.LastPlayedDate != source.LastPlayedDate);
        return conflict ? AdoptionRecordStatus.TargetStateConflict : AdoptionRecordStatus.NonemptyTargetNotSupported;
    }

    private static IEnumerable<(string Type, string Key, string Value)> ProviderKeys(string type, IReadOnlyDictionary<string, string> ids)
        => ids.Where(p => !string.IsNullOrEmpty(p.Value)).Select(p => (type, p.Key.ToLowerInvariant(), p.Value));
}
