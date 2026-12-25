#nullable disable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Querying;

namespace Tesserafin.Controller.Persistence;

/// <summary>
/// Provides an interface to implement an Item repository.
/// </summary>
public interface IItemRepository
{
    /// <summary>Gets the distinct positive production years present in catalogue metadata.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The ordered years, without loading complete media items.</returns>
    Task<IReadOnlyList<int>> GetProductionYearsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Retrieves the item.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <returns>BaseItem.</returns>
    BaseItem RetrieveItem(Guid id);

    /// <summary>
    /// Retrieves several items in one read.
    /// </summary>
    /// <param name="ids">The ids.</param>
    /// <returns>The items that exist, in no given order.</returns>
    IReadOnlyList<BaseItem> RetrieveItems(IReadOnlyCollection<Guid> ids);

    /// <summary>
    /// Gets the other versions of several videos in one read.
    /// </summary>
    /// <param name="primaryIds">The ids of the main versions.</param>
    /// <returns>The ids of the other versions, by main version.</returns>
    ILookup<Guid, Guid> GetVersionIds(IReadOnlyCollection<Guid> primaryIds);

    /// <summary>
    /// Gets the items.
    /// </summary>
    /// <param name="filter">The query.</param>
    /// <returns>QueryResult&lt;BaseItem&gt;.</returns>
    QueryResult<BaseItem> GetItems(InternalItemsQuery filter);

    /// <summary>
    /// Gets the item ids list.
    /// </summary>
    /// <param name="filter">The query.</param>
    /// <returns>List&lt;Guid&gt;.</returns>
    IReadOnlyList<Guid> GetItemIdsList(InternalItemsQuery filter);

    /// <summary>
    /// Gets the item list.
    /// </summary>
    /// <param name="filter">The query.</param>
    /// <returns>List&lt;BaseItem&gt;.</returns>
    IReadOnlyList<BaseItem> GetItemList(InternalItemsQuery filter);

    /// <summary>
    /// Gets the item list. Used mainly by the Latest api endpoint.
    /// </summary>
    /// <param name="filter">The query.</param>
    /// <param name="collectionType">Collection Type.</param>
    /// <returns>List&lt;BaseItem&gt;.</returns>
    IReadOnlyList<BaseItem> GetLatestItemList(InternalItemsQuery filter, CollectionType collectionType);

    /// <summary>
    /// Checks if an item has been persisted to the database.
    /// </summary>
    /// <param name="id">The id to check.</param>
    /// <returns>True if the item exists, otherwise false.</returns>
    Task<bool> ItemExistsAsync(Guid id);

    /// <summary>
    /// Gets genres with item counts.
    /// </summary>
    /// <param name="filter">The query filter.</param>
    /// <returns>The genres and their item counts.</returns>
    QueryResult<(BaseItem Item, ItemCounts ItemCounts)> GetGenres(InternalItemsQuery filter);

    /// <summary>
    /// Gets music genres with item counts.
    /// </summary>
    /// <param name="filter">The query filter.</param>
    /// <returns>The music genres and their item counts.</returns>
    QueryResult<(BaseItem Item, ItemCounts ItemCounts)> GetMusicGenres(InternalItemsQuery filter);

    /// <summary>
    /// Gets studios with item counts.
    /// </summary>
    /// <param name="filter">The query filter.</param>
    /// <returns>The studios and their item counts.</returns>
    QueryResult<(BaseItem Item, ItemCounts ItemCounts)> GetStudios(InternalItemsQuery filter);

    /// <summary>
    /// Gets artists with item counts.
    /// </summary>
    /// <param name="filter">The query filter.</param>
    /// <returns>The artists and their item counts.</returns>
    QueryResult<(BaseItem Item, ItemCounts ItemCounts)> GetArtists(InternalItemsQuery filter);

    /// <summary>
    /// Gets album artists with item counts.
    /// </summary>
    /// <param name="filter">The query filter.</param>
    /// <returns>The album artists and their item counts.</returns>
    QueryResult<(BaseItem Item, ItemCounts ItemCounts)> GetAlbumArtists(InternalItemsQuery filter);

    /// <summary>
    /// Gets all artists with item counts.
    /// </summary>
    /// <param name="filter">The query filter.</param>
    /// <returns>All artists and their item counts.</returns>
    QueryResult<(BaseItem Item, ItemCounts ItemCounts)> GetAllArtists(InternalItemsQuery filter);

    /// <summary>
    /// Gets all music genre names.
    /// </summary>
    /// <returns>The list of music genre names.</returns>
    IReadOnlyList<string> GetMusicGenreNames();

    /// <summary>
    /// Gets all studio names.
    /// </summary>
    /// <returns>The list of studio names.</returns>
    IReadOnlyList<string> GetStudioNames();

    /// <summary>
    /// Gets all genre names.
    /// </summary>
    /// <returns>The list of genre names.</returns>
    IReadOnlyList<string> GetGenreNames();

    /// <summary>
    /// Gets all artist names.
    /// </summary>
    /// <returns>The list of artist names.</returns>
    IReadOnlyList<string> GetAllArtistNames();

    /// <summary>
    /// Gets legacy query filters aggregated from the database.
    /// </summary>
    /// <param name="filter">The query filter.</param>
    /// <returns>Aggregated filter values.</returns>
    QueryFiltersLegacy GetQueryFiltersLegacy(InternalItemsQuery filter);
}
