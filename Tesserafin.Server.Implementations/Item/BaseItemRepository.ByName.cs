#pragma warning disable RS0030 // Do not use banned APIs

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tesserafin.Controller.Entities;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Querying;
using BaseItemDto = Tesserafin.Controller.Entities.BaseItem;

namespace Tesserafin.Server.Implementations.Item;

public sealed partial class BaseItemRepository
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<int>> GetProductionYearsAsync(CancellationToken cancellationToken)
    {
        var context = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            return await context.BaseItems.AsNoTracking()
                .Where(item => item.ProductionYear.HasValue && item.ProductionYear > 0)
                .Select(item => item.ProductionYear!.Value)
                .Distinct()
                .Order()
                .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public QueryResult<(BaseItemDto Item, ItemCounts? ItemCounts)> GetAllArtists(InternalItemsQuery filter)
    {
        return GetItemValues(filter, _getAllArtistsValueTypes, _itemTypeLookup.BaseItemKindNames[BaseItemKind.MusicArtist]);
    }

    /// <inheritdoc />
    public QueryResult<(BaseItemDto Item, ItemCounts? ItemCounts)> GetArtists(InternalItemsQuery filter)
    {
        return GetItemValues(filter, _getArtistValueTypes, _itemTypeLookup.BaseItemKindNames[BaseItemKind.MusicArtist]);
    }

    /// <inheritdoc />
    public QueryResult<(BaseItemDto Item, ItemCounts? ItemCounts)> GetAlbumArtists(InternalItemsQuery filter)
    {
        return GetItemValues(filter, _getAlbumArtistValueTypes, _itemTypeLookup.BaseItemKindNames[BaseItemKind.MusicArtist]);
    }

    /// <inheritdoc />
    public QueryResult<(BaseItemDto Item, ItemCounts? ItemCounts)> GetStudios(InternalItemsQuery filter)
    {
        return GetItemValues(filter, _getStudiosValueTypes, _itemTypeLookup.BaseItemKindNames[BaseItemKind.Studio]);
    }

    /// <inheritdoc />
    public QueryResult<(BaseItemDto Item, ItemCounts? ItemCounts)> GetGenres(InternalItemsQuery filter)
    {
        return GetItemValues(filter, _getGenreValueTypes, _itemTypeLookup.BaseItemKindNames[BaseItemKind.Genre]);
    }

    /// <inheritdoc />
    public QueryResult<(BaseItemDto Item, ItemCounts? ItemCounts)> GetMusicGenres(InternalItemsQuery filter)
    {
        return GetItemValues(filter, _getGenreValueTypes, _itemTypeLookup.BaseItemKindNames[BaseItemKind.MusicGenre]);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetStudioNames()
    {
        return GetItemValueNames(_getStudiosValueTypes, [], []);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetAllArtistNames()
    {
        return GetItemValueNames(_getAllArtistsValueTypes, [], []);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetMusicGenreNames()
    {
        return GetItemValueNames(
            _getGenreValueTypes,
            _itemTypeLookup.MusicGenreTypes,
            []);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetGenreNames()
    {
        return GetItemValueNames(
            _getGenreValueTypes,
            [],
            _itemTypeLookup.MusicGenreTypes);
    }

    private string[] GetItemValueNames(IReadOnlyList<ItemValueType> itemValueTypes, IReadOnlyList<string> withItemTypes, IReadOnlyList<string> excludeItemTypes)
    {
        using var context = _dbProvider.CreateDbContext();

        IQueryable<BaseItemEntity> items = context.BaseItems;
        if (withItemTypes.Count > 0)
        {
            items = items.Where(e => withItemTypes.Contains(e.Type));
        }

        if (excludeItemTypes.Count > 0)
        {
            items = items.Where(e => !excludeItemTypes.Contains(e.Type));
        }

        return NamesOf(ValuesOf(context, itemValueTypes, items)).ToArray();
    }

    /// <summary>
    /// Gets the values that at least one of the items has.
    /// </summary>
    /// <remarks>
    /// It starts from the values, which are few, and stops at the first item that has each of them. A join would
    /// read every value of every item.
    /// </remarks>
    /// <param name="context">The context.</param>
    /// <param name="types">The types of the values.</param>
    /// <param name="items">The items.</param>
    /// <returns>The values.</returns>
    private static IQueryable<ItemValue> ValuesOf(Database.Implementations.TesserafinDbContext context, IReadOnlyList<ItemValueType> types, IQueryable<BaseItemEntity> items)
        => context.ItemValues.Where(value => types.Contains(value.Type) && value.BaseItemsMap!.Any(map => items.Any(item => item.Id == map.ItemId)));

    /// <summary>
    /// Gets one name for the values that differ only by case, accents or punctuation.
    /// </summary>
    /// <param name="values">The values.</param>
    /// <returns>The names.</returns>
    private static IQueryable<string> NamesOf(IQueryable<ItemValue> values)
        => values.GroupBy(value => value.CleanValue).Select(group => group.Min(value => value.Value)!);

    private QueryResult<(BaseItemDto Item, ItemCounts? ItemCounts)> GetItemValues(InternalItemsQuery filter, IReadOnlyList<ItemValueType> itemValueTypes, string returnType)
    {
        ArgumentNullException.ThrowIfNull(filter);

        if (!filter.Limit.HasValue)
        {
            filter.EnableTotalRecordCount = false;
        }

        using var context = _dbProvider.CreateDbContext();

        var innerQueryFilter = TranslateQuery(context.BaseItems.Where(e => e.Id != EF.Constant(PlaceholderId)), context, new InternalItemsQuery(filter.User)
        {
            ExcludeItemTypes = filter.ExcludeItemTypes,
            IncludeItemTypes = filter.IncludeItemTypes,
            MediaTypes = filter.MediaTypes,
            AncestorIds = filter.AncestorIds,
            ItemIds = filter.ItemIds,

            // The items whose values are listed: those the user is refused by id add none (GHSA-c5pr-6h39-jp86).
            ExcludeItemIds = filter.ExcludeItemIds,
            TopParentIds = filter.TopParentIds,
            ParentId = filter.ParentId,
            IsAiring = filter.IsAiring,
            IsMovie = filter.IsMovie,
            IsSports = filter.IsSports,
            IsKids = filter.IsKids,
            IsNews = filter.IsNews,
            IsSeries = filter.IsSeries
        });

        // Keep this as an IQueryable sub-select. Materializing to a list would inline one
        // bound parameter per CleanValue and hit SQLite's variable cap on libraries with
        // high-cardinality value types (e.g. tens of thousands of artists).
        var matchingCleanValues = ValuesOf(context, itemValueTypes, innerQueryFilter).Select(value => value.CleanValue);

        var innerQuery = PrepareItemQuery(context, filter)
            .Where(e => e.Type == returnType)
            .Where(e => matchingCleanValues.Contains(e.CleanName!));

        var outerQueryFilter = new InternalItemsQuery(filter.User)
        {
            IsPlayed = filter.IsPlayed,
            IsFavorite = filter.IsFavorite,
            IsFavoriteOrLiked = filter.IsFavoriteOrLiked,
            IsLiked = filter.IsLiked,
            IsLocked = filter.IsLocked,
            NameLessThan = filter.NameLessThan,
            NameStartsWith = filter.NameStartsWith,
            NameStartsWithOrGreater = filter.NameStartsWithOrGreater,
            Tags = filter.Tags,
            OfficialRatings = filter.OfficialRatings,
            StudioIds = filter.StudioIds,
            GenreIds = filter.GenreIds,
            Genres = filter.Genres,
            Years = filter.Years,
            NameContains = filter.NameContains,
            SearchTerm = filter.SearchTerm,
            ExcludeItemIds = filter.ExcludeItemIds
        };

        // Collapse rows that share a PresentationUniqueKey (e.g. alternate versions) by picking
        // the lowest Id per group. For MusicArtist, prefer the entity from a library the user
        // can actually access,since the same artist can have a folder in multiple libraries.
        // Keep as an IQueryable sub-select so paging is applied AFTER
        // ApplyOrder runs the caller's actual sort.
        var masterQuery = TranslateQuery(innerQuery, context, outerQueryFilter);
        var isMusicArtist = returnType == _itemTypeLookup.BaseItemKindNames[BaseItemKind.MusicArtist];
        var representativeIds = isMusicArtist
            ? masterQuery
                .GroupBy(e => e.PresentationUniqueKey)
                .Select(g => g
                    .OrderBy(e => filter.TopParentIds.Contains(e.TopParentId ?? Guid.Empty) ? 0 : 1)
                    .ThenBy(e => e.Id)
                    .First().Id)
            : masterQuery
                .GroupBy(e => e.PresentationUniqueKey)
                .Select(g => g.Min(e => e.Id));

        var result = new QueryResult<(BaseItemDto, ItemCounts?)>();
        if (filter.EnableTotalRecordCount)
        {
            result.TotalRecordCount = representativeIds.Count();
        }

        var query = ApplyNavigations(
                context.BaseItems.AsNoTracking().AsSingleQuery().Where(e => representativeIds.Contains(e.Id)),
                filter);

        query = ApplyOrder(query, filter, context);

        if (filter.StartIndex.HasValue && filter.StartIndex.Value > 0)
        {
            query = query.Skip(filter.StartIndex.Value);
        }

        if (filter.Limit.HasValue)
        {
            query = query.Take(filter.Limit.Value);
        }

        result.StartIndex = filter.StartIndex ?? 0;
        var page = query.ToArray();
        var counts = filter.IncludeItemTypes.Length > 0
            ? CountItemsByCleanName(context, filter, itemValueTypes, page.Select(e => e.CleanName ?? string.Empty).ToArray())
            : [];
        result.Items =
        [
            .. page
                .Select(e => (Item: DeserializeBaseItem(e, filter.SkipDeserialization), Counts: counts.GetValueOrDefault(e.CleanName ?? string.Empty)))
                .Where(e => e.Item is not null)
                .Select(e => (e.Item!, e.Counts))
        ];

        return result;
    }

    private Dictionary<string, ItemCounts> CountItemsByCleanName(
        Database.Implementations.TesserafinDbContext context,
        InternalItemsQuery filter,
        IReadOnlyList<ItemValueType> itemValueTypes,
        string[] cleanNames)
    {
        var typeSubQuery = new InternalItemsQuery(filter.User)
        {
            ExcludeItemTypes = filter.ExcludeItemTypes,
            IncludeItemTypes = filter.IncludeItemTypes,
            MediaTypes = filter.MediaTypes,
            AncestorIds = filter.AncestorIds,
            ExcludeItemIds = filter.ExcludeItemIds,
            ItemIds = filter.ItemIds,
            TopParentIds = filter.TopParentIds,
            ParentId = filter.ParentId,
            IsPlayed = filter.IsPlayed
        };

        var items = TranslateQuery(context.BaseItems.Where(e => e.Id != EF.Constant(PlaceholderId)), context, typeSubQuery);

        var seriesTypeName = _itemTypeLookup.BaseItemKindNames[BaseItemKind.Series];
        var movieTypeName = _itemTypeLookup.BaseItemKindNames[BaseItemKind.Movie];
        var episodeTypeName = _itemTypeLookup.BaseItemKindNames[BaseItemKind.Episode];
        var musicAlbumTypeName = _itemTypeLookup.BaseItemKindNames[BaseItemKind.MusicAlbum];
        var musicArtistTypeName = _itemTypeLookup.BaseItemKindNames[BaseItemKind.MusicArtist];
        var audioTypeName = _itemTypeLookup.BaseItemKindNames[BaseItemKind.Audio];
        var trailerTypeName = _itemTypeLookup.BaseItemKindNames[BaseItemKind.Trailer];

        // A song has its artist twice when that is also the artist of the album, and counts once.
        // EF.Parameter: there can be thousands of names when the request has no limit.
        // DefaultIfEmpty makes a left join, which SQLite starts from the names. It could otherwise go through the
        // whole library again for each name.
        return context.ItemValues
            .Where(value => itemValueTypes.Contains(value.Type) && EF.Parameter(cleanNames).Contains(value.CleanValue))
            .Join(context.ItemValuesMap, value => value.ItemValueId, map => map.ItemValueId, (value, map) => new { value.CleanValue, map.ItemId })
            .SelectMany(value => items.Where(item => item.Id == value.ItemId).DefaultIfEmpty(), (value, item) => new { CleanName = value.CleanValue, Type = item == null ? null : item.Type, Id = item == null ? null : (Guid?)item.Id })
            .Distinct()
            .GroupBy(x => new { x.CleanName, x.Type })
            .Select(g => new { g.Key.CleanName, g.Key.Type, Count = g.Count() })
            .AsEnumerable()
            .GroupBy(x => x.CleanName)
            .ToDictionary(
                g => g.Key,
                g => new ItemCounts
                {
                    SeriesCount = g.Where(x => x.Type == seriesTypeName).Sum(x => x.Count),
                    EpisodeCount = g.Where(x => x.Type == episodeTypeName).Sum(x => x.Count),
                    MovieCount = g.Where(x => x.Type == movieTypeName).Sum(x => x.Count),
                    AlbumCount = g.Where(x => x.Type == musicAlbumTypeName).Sum(x => x.Count),
                    ArtistCount = g.Where(x => x.Type == musicArtistTypeName).Sum(x => x.Count),
                    SongCount = g.Where(x => x.Type == audioTypeName).Sum(x => x.Count),
                    TrailerCount = g.Where(x => x.Type == trailerTypeName).Sum(x => x.Count),
                });
    }
}
