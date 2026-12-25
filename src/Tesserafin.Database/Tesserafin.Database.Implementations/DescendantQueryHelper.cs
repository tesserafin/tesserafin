using System;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations.MatchCriteria;

namespace Tesserafin.Database.Implementations;

/// <summary>
/// Finds folders from what they contain: through the ancestors of an item, and through the links of playlists and collections.
/// </summary>
public static class DescendantQueryHelper
{
    /// <summary>
    /// Gets a queryable of all folder IDs that have any descendant matching the specified criteria.
    /// Can be used in LINQ .Contains() expressions.
    /// </summary>
    /// <param name="context">Database context.</param>
    /// <param name="criteria">The matching criteria to apply.</param>
    /// <returns>Queryable of folder IDs.</returns>
    public static IQueryable<Guid> GetFolderIdsMatching(TesserafinDbContext context, FolderMatchCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(criteria);
        var matchingItemIds = criteria switch
        {
            HasSubtitles => context.MediaStreamInfos
                .Where(ms => ms.StreamType == MediaStreamTypeEntity.Subtitle)
                .Select(ms => ms.ItemId)
                .Distinct()
                .ToHashSet(),
            HasChapterImages => context.Chapters
                .Where(c => c.ImagePath != null)
                .Select(c => c.ItemId)
                .Distinct()
                .ToHashSet(),
            HasMediaStreamType m => GetMatchingMediaStreamItemIds(context, m),
            _ => throw new ArgumentOutOfRangeException(nameof(criteria), $"Unknown criteria type: {criteria.GetType().Name}")
        };

        var ancestors = TraverseHierarchyUp(context, matchingItemIds);

        return ancestors.AsQueryable();
    }

    private static HashSet<Guid> GetMatchingMediaStreamItemIds(TesserafinDbContext context, HasMediaStreamType criteria)
    {
        var query = context.MediaStreamInfos
            .Where(ms => ms.StreamType == criteria.StreamType
                   && (criteria.Language.Contains(ms.Language)
                       || (criteria.Language.Contains("und") && string.IsNullOrEmpty(ms.Language)))); // und = undetermined

        if (criteria.IsExternal.HasValue)
        {
            var isExternal = criteria.IsExternal.Value;
            query = query.Where(ms => ms.IsExternal == isExternal);
        }

        return query.Select(ms => ms.ItemId).Distinct().ToHashSet();
    }

    /// <summary>
    /// Traverses UP the hierarchy from items to find all ancestor folders.
    /// </summary>
    private static HashSet<Guid> TraverseHierarchyUp(TesserafinDbContext context, ICollection<Guid> startIds)
    {
        var ancestors = new HashSet<Guid>();
        var itemStack = new HashSet<Guid>(startIds);

        while (itemStack.Count != 0)
        {
            var currentItems = itemStack.ToArray();
            itemStack.Clear();

            var ancestorParents = context.AncestorIds
                .WhereOneOrMany(currentItems, e => e.ItemId)
                .Select(e => e.ParentItemId)
                .ToArray();

            var linkedParents = context.LinkedChildren
                .WhereOneOrMany(currentItems, e => e.ChildId)
                .Select(e => e.ParentId)
                .ToArray();

            foreach (var parentId in ancestorParents.Concat(linkedParents))
            {
                if (ancestors.Add(parentId))
                {
                    itemStack.Add(parentId);
                }
            }
        }

        return ancestors;
    }
}
