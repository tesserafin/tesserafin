#pragma warning disable RS0030 // Do not use banned APIs

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Persistence;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Database.Implementations;
using Tesserafin.Extensions;
using Tesserafin.Model.Dto;

namespace Tesserafin.Server.Implementations.Item;

/// <summary>
/// Provides item counting and played-status query operations.
/// </summary>
public class ItemCountService : IItemCountService
{
    private readonly IDbContextFactory<TesserafinDbContext> _dbProvider;
    private readonly IItemTypeLookup _itemTypeLookup;
    private readonly IItemQueryHelpers _queryHelpers;

    /// <summary>
    /// Initializes a new instance of the <see cref="ItemCountService"/> class.
    /// </summary>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="itemTypeLookup">The item type lookup.</param>
    /// <param name="queryHelpers">The shared query helpers.</param>
    public ItemCountService(
        IDbContextFactory<TesserafinDbContext> dbProvider,
        IItemTypeLookup itemTypeLookup,
        IItemQueryHelpers queryHelpers)
    {
        _dbProvider = dbProvider;
        _itemTypeLookup = itemTypeLookup;
        _queryHelpers = queryHelpers;
    }

    /// <inheritdoc/>
    public int GetCount(InternalItemsQuery filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        _queryHelpers.PrepareFilterQuery(filter);

        using var context = _dbProvider.CreateDbContext();
        var dbQuery = _queryHelpers.TranslateQuery(context.BaseItems.AsNoTracking(), context, filter);

        return dbQuery.Count();
    }

    /// <inheritdoc />
    public ItemCounts GetItemCounts(InternalItemsQuery filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        _queryHelpers.PrepareFilterQuery(filter);

        using var context = _dbProvider.CreateDbContext();
        var dbQuery = _queryHelpers.TranslateQuery(context.BaseItems.AsNoTracking(), context, filter);

        var counts = dbQuery
            .GroupBy(x => x.Type)
            .Select(x => new { x.Key, Count = x.Count() })
            .ToArray();

        var lookup = _itemTypeLookup.BaseItemKindNames;
        var result = new ItemCounts
        {
            ItemCount = counts.Sum(c => c.Count)
        };
        foreach (var count in counts)
        {
            if (string.Equals(count.Key, lookup[BaseItemKind.MusicAlbum], StringComparison.Ordinal))
            {
                result.AlbumCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.MusicArtist], StringComparison.Ordinal))
            {
                result.ArtistCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.Episode], StringComparison.Ordinal))
            {
                result.EpisodeCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.Movie], StringComparison.Ordinal))
            {
                result.MovieCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.MusicVideo], StringComparison.Ordinal))
            {
                result.MusicVideoCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.LiveTvProgram], StringComparison.Ordinal))
            {
                result.ProgramCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.Series], StringComparison.Ordinal))
            {
                result.SeriesCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.Audio], StringComparison.Ordinal))
            {
                result.SongCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.Trailer], StringComparison.Ordinal))
            {
                result.TrailerCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.BoxSet], StringComparison.Ordinal))
            {
                result.BoxSetCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.Book], StringComparison.Ordinal))
            {
                result.BookCount = count.Count;
            }
        }

        return result;
    }

    /// <inheritdoc />
    public ItemCounts GetItemCountsForNameItem(BaseItemKind kind, Guid id, BaseItemKind[] relatedItemKinds, InternalItemsQuery accessFilter)
    {
        using var context = _dbProvider.CreateDbContext();

        var item = context.BaseItems.AsNoTracking()
            .Where(e => e.Id == id)
            .Select(e => new { e.Name, e.CleanName })
            .FirstOrDefault();

        if (item is null)
        {
            return new ItemCounts();
        }

        IQueryable<BaseItemEntity> baseQuery;
        switch (kind)
        {
            case BaseItemKind.Person:
                baseQuery = context.PeopleBaseItemMap
                    .AsNoTracking()
                    .Where(m => m.People.CleanName == item.CleanName)
                    .Select(m => m.Item);
                break;
            case BaseItemKind.MusicArtist:
                baseQuery = context.ItemValuesMap
                    .AsNoTracking()
                    .Where(ivm => ivm.ItemValue.CleanValue == item.CleanName
                        && (ivm.ItemValue.Type == ItemValueType.Artist || ivm.ItemValue.Type == ItemValueType.AlbumArtist))
                    .Select(ivm => ivm.Item);
                break;
            case BaseItemKind.Genre:
            case BaseItemKind.MusicGenre:
                baseQuery = context.ItemValuesMap
                    .AsNoTracking()
                    .Where(ivm => ivm.ItemValue.CleanValue == item.CleanName
                        && ivm.ItemValue.Type == ItemValueType.Genre)
                    .Select(ivm => ivm.Item);
                break;
            case BaseItemKind.Studio:
                baseQuery = context.ItemValuesMap
                    .AsNoTracking()
                    .Where(ivm => ivm.ItemValue.CleanValue == item.CleanName
                        && ivm.ItemValue.Type == ItemValueType.Studios)
                    .Select(ivm => ivm.Item);
                break;
            case BaseItemKind.Year:
                if (int.TryParse(item.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var year))
                {
                    baseQuery = context.BaseItems
                        .AsNoTracking()
                        .Where(e => e.ProductionYear == year);
                }
                else
                {
                    return new ItemCounts();
                }

                break;
            default:
                return new ItemCounts();
        }

        var typeNames = relatedItemKinds.Select(k => _itemTypeLookup.BaseItemKindNames[k]).ToArray();
        baseQuery = baseQuery.Where(e => typeNames.Contains(e.Type));

        baseQuery = _queryHelpers.ApplyAccessFiltering(context, baseQuery, accessFilter);

        var counts = baseQuery
            .GroupBy(x => x.Type)
            .Select(x => new { x.Key, Count = x.Count() })
            .ToArray();

        var lookup = _itemTypeLookup.BaseItemKindNames;
        var result = new ItemCounts();
        var totalCount = 0;

        foreach (var count in counts)
        {
            totalCount += count.Count;

            if (string.Equals(count.Key, lookup[BaseItemKind.MusicAlbum], StringComparison.Ordinal))
            {
                result.AlbumCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.MusicArtist], StringComparison.Ordinal))
            {
                result.ArtistCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.Episode], StringComparison.Ordinal))
            {
                result.EpisodeCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.Movie], StringComparison.Ordinal))
            {
                result.MovieCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.MusicVideo], StringComparison.Ordinal))
            {
                result.MusicVideoCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.LiveTvProgram], StringComparison.Ordinal))
            {
                result.ProgramCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.Series], StringComparison.Ordinal))
            {
                result.SeriesCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.Audio], StringComparison.Ordinal))
            {
                result.SongCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.Trailer], StringComparison.Ordinal))
            {
                result.TrailerCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.BoxSet], StringComparison.Ordinal))
            {
                result.BoxSetCount = count.Count;
            }
            else if (string.Equals(count.Key, lookup[BaseItemKind.Book], StringComparison.Ordinal))
            {
                result.BookCount = count.Count;
            }
        }

        result.ItemCount = totalCount;

        return result;
    }

    /// <inheritdoc/>
    public IReadOnlyDictionary<Guid, MediaCounts> GetPlayedAndTotalCounts(IReadOnlyCollection<Guid> folderIds, User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (folderIds.Count == 0)
        {
            return new Dictionary<Guid, MediaCounts>();
        }

        using var dbContext = _dbProvider.CreateDbContext();
        var folders = folderIds.ToArray();
        var media = _queryHelpers.ApplyAccessFiltering(dbContext, dbContext.BaseItems.Where(item => !item.IsFolder && !item.IsVirtualItem), new InternalItemsQuery(user));

        var counts = GetMediaOf(dbContext, folders, media, user.Id)
            .GroupBy(item => item.FolderId)
            .Select(folder => new { folder.Key, Total = folder.Count(), Played = folder.Count(item => item.Played), InProgress = folder.Count(item => item.InProgress) })
            .ToDictionary(folder => folder.Key, folder => new MediaCounts(folder.Played, folder.Total, folder.InProgress));

        foreach (var (folder, collections) in GetNestedCollections(dbContext, folders))
        {
            var found = GetMediaOf(dbContext, collections, media, user.Id)
                .Select(item => new { item.Id, item.Played, item.InProgress })
                .Distinct()
                .GroupBy(_ => 1)
                .Select(all => new { Total = all.Count(), Played = all.Count(item => item.Played), InProgress = all.Count(item => item.InProgress) })
                .FirstOrDefault();
            counts[folder] = found is null ? default : new MediaCounts(found.Played, found.Total, found.InProgress);
        }

        return counts;
    }

    /// <inheritdoc/>
    public IReadOnlyDictionary<Guid, int> GetChildCounts(IReadOnlyCollection<Guid> parentIds, User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        using var dbContext = _dbProvider.CreateDbContext();
        var ids = parentIds.ToArray();
        var children = _queryHelpers.ApplyAccessFiltering(dbContext, dbContext.BaseItems.Where(child => !child.IsVirtualItem), new InternalItemsQuery(user));

        var counts = children
            .Where(child => child.ParentId != null)
            .WhereOneOrMany(ids, child => child.ParentId!.Value)
            .GroupBy(child => child.ParentId!.Value)
            .Select(folder => new { folder.Key, Count = folder.Count() })
            .ToDictionary(folder => folder.Key, folder => folder.Count);

        var links = dbContext.LinkedChildren
            .WhereOneOrMany(ids, link => link.ParentId)
            .Join(children, link => link.ChildId, child => child.Id, (link, child) => link.ParentId)
            .GroupBy(folder => folder)
            .Select(folder => new { folder.Key, Count = folder.Count() });
        foreach (var folder in links)
        {
            counts[folder.Key] = folder.Count;
        }

        return counts;
    }

    /// <inheritdoc/>
    public IReadOnlyDictionary<Guid, int> GetSeasonCounts(IReadOnlyCollection<Guid> seriesIds, User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        using var dbContext = _dbProvider.CreateDbContext();
        var type = _itemTypeLookup.BaseItemKindNames[BaseItemKind.Season];

        return _queryHelpers.ApplyAccessFiltering(dbContext, dbContext.BaseItems.Where(season => season.Type == type && !season.IsVirtualItem && season.IndexNumber > 0), new InternalItemsQuery(user))
            .Where(season => season.ParentId != null)
            .WhereOneOrMany([.. seriesIds], season => season.ParentId!.Value)
            .GroupBy(season => season.ParentId!.Value)
            .Select(series => new { series.Key, Count = series.Count() })
            .ToDictionary(series => series.Key, series => series.Count);
    }

    // The media in the folders at any depth, those that the folders link to, and those in the folders they link to.
    private static IQueryable<FolderMedia> GetMediaOf(TesserafinDbContext context, Guid[] folders, IQueryable<BaseItemEntity> media, Guid userId)
    {
        var items = media.Select(item => new
        {
            item.Id,
            Played = item.UserData!.Any(data => data.UserId == userId && data.Played),
            InProgress = item.UserData!.Any(data => data.UserId == userId && data.PlaybackPositionTicks > 0)
        });
        var links = context.LinkedChildren.WhereOneOrMany(folders, link => link.ParentId);

        return context.AncestorIds
            .WhereOneOrMany(folders, ancestor => ancestor.ParentItemId)
            .Join(items, ancestor => ancestor.ItemId, item => item.Id, (ancestor, item) => new FolderMedia { FolderId = ancestor.ParentItemId, Id = item.Id, Played = item.Played, InProgress = item.InProgress })
            .Union(links
                .Join(items, link => link.ChildId, item => item.Id, (link, item) => new FolderMedia { FolderId = link.ParentId, Id = item.Id, Played = item.Played, InProgress = item.InProgress }))
            .Union(links
                .Where(link => link.Child!.IsFolder)
                .Join(context.AncestorIds, link => link.ChildId, ancestor => ancestor.ParentItemId, (link, ancestor) => new { link.ParentId, ancestor.ItemId })
                .Join(items, link => link.ItemId, item => item.Id, (link, item) => new FolderMedia { FolderId = link.ParentId, Id = item.Id, Played = item.Played, InProgress = item.InProgress }));
    }

    // A collection may contain collections, at any depth: they are listed with the folder that they are in.
    private static List<(Guid Folder, Guid[] Collections)> GetNestedCollections(TesserafinDbContext context, Guid[] folders)
    {
        var links = new List<KeyValuePair<Guid, Guid>>();
        var known = folders.ToHashSet();
        for (var parents = folders; parents.Length > 0;)
        {
            var found = context.LinkedChildren
                .WhereOneOrMany(parents, link => link.ParentId)
                .Where(link => link.Child!.IsFolder && context.LinkedChildren.Any(next => next.ParentId == link.ChildId))
                .Select(link => new { link.ParentId, link.ChildId })
                .ToArray();
            links.AddRange(found.Select(link => KeyValuePair.Create(link.ParentId, link.ChildId)));
            parents = [.. found.Select(link => link.ChildId).Where(known.Add)];
        }

        var children = links.ToLookup(link => link.Key, link => link.Value);
        var nested = new List<(Guid Folder, Guid[] Collections)>();
        foreach (var folder in folders.Where(children.Contains))
        {
            var collections = new HashSet<Guid> { folder };
            var pending = new Stack<Guid>(collections);
            while (pending.TryPop(out var collection))
            {
                foreach (var child in children[collection].Where(collections.Add))
                {
                    pending.Push(child);
                }
            }

            nested.Add((folder, [.. collections]));
        }

        return nested;
    }

    private sealed class FolderMedia
    {
        public Guid FolderId { get; init; }

        public Guid Id { get; init; }

        public bool Played { get; init; }

        public bool InProgress { get; init; }
    }
}
