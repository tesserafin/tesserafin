using System;
using System.Collections.Generic;
using Tesserafin.Controller.Entities;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Dto;

namespace Tesserafin.Controller.Persistence;

/// <summary>
/// Provides item counting and played-status query operations.
/// </summary>
public interface IItemCountService
{
    /// <summary>
    /// Gets the count of items matching the filter.
    /// </summary>
    /// <param name="filter">The query filter.</param>
    /// <returns>The item count.</returns>
    int GetCount(InternalItemsQuery filter);

    /// <summary>
    /// Gets item counts grouped by type.
    /// </summary>
    /// <param name="filter">The query filter.</param>
    /// <returns>The item counts by type.</returns>
    ItemCounts GetItemCounts(InternalItemsQuery filter);

    /// <summary>
    /// Gets item counts for a "by-name" item using an optimized query.
    /// </summary>
    /// <param name="kind">The kind of the name item.</param>
    /// <param name="id">The ID of the name item.</param>
    /// <param name="relatedItemKinds">The item kinds to count.</param>
    /// <param name="accessFilter">A pre-configured query with user access filtering settings.</param>
    /// <returns>The item counts grouped by type.</returns>
    ItemCounts GetItemCountsForNameItem(BaseItemKind kind, Guid id, BaseItemKind[] relatedItemKinds, InternalItemsQuery accessFilter);

    /// <summary>
    /// Counts the media in folders that a user may see, those that the user played and those that the user left in the middle: at any
    /// depth, and also those that a playlist or a collection links to.
    /// </summary>
    /// <param name="folderIds">The ids of the folders.</param>
    /// <param name="user">The user.</param>
    /// <returns>The counts by folder id. Folders without media are left out.</returns>
    IReadOnlyDictionary<Guid, MediaCounts> GetPlayedAndTotalCounts(IReadOnlyCollection<Guid> folderIds, User user);

    /// <summary>
    /// Counts the children of folders that a user may see: the items that a playlist or a collection links to, or
    /// the items that are in the folder.
    /// </summary>
    /// <param name="parentIds">The ids of the folders.</param>
    /// <param name="user">The user.</param>
    /// <returns>The number of children by folder id. Folders without children are left out.</returns>
    IReadOnlyDictionary<Guid, int> GetChildCounts(IReadOnlyCollection<Guid> parentIds, User user);

    /// <summary>
    /// Counts the seasons of series that a user may see, without the specials.
    /// </summary>
    /// <param name="seriesIds">The ids of the series.</param>
    /// <param name="user">The user.</param>
    /// <returns>The number of seasons by series id. Series without seasons are left out.</returns>
    IReadOnlyDictionary<Guid, int> GetSeasonCounts(IReadOnlyCollection<Guid> seriesIds, User user);
}
