#pragma warning disable CA1002, CS1591

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.Dto;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Providers;
using Tesserafin.Controller.Resolvers;
using Tesserafin.Controller.Sorting;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Model.IO;
using Tesserafin.Model.Querying;
using Genre = Tesserafin.Controller.Entities.Genre;
using LinkedChildType = Tesserafin.Controller.Entities.LinkedChildType;
using Person = Tesserafin.Controller.Entities.Person;

namespace Tesserafin.Controller.Library
{
    /// <summary>
    /// Interface ILibraryManager.
    /// </summary>
    public interface ILibraryManager : IItemResolutionPolicy
    {
        /// <summary>Gets the shared application root.</summary>
        AggregateFolder RootFolder { get; }

        /// <summary>
        /// Resolves the path.
        /// </summary>
        /// <param name="fileInfo">The file information.</param>
        /// <param name="parent">The parent.</param>
        /// <param name="directoryService">An instance of <see cref="IDirectoryService"/>.</param>
        /// <param name="collectionType">The collection type of the library containing this item.</param>
        /// <returns>BaseItem.</returns>
        BaseItem? ResolvePath(
            FileSystemMetadata fileInfo,
            Folder? parent = null,
            IDirectoryService? directoryService = null,
            CollectionType? collectionType = null);

        /// <summary>
        /// Resolves a video file as an alternate version of a primary video, ensuring the result
        /// has the same concrete type as the primary (e.g. Movie instead of generic Video).
        /// Also cleans up any existing item with the wrong type from a previous scan.
        /// </summary>
        /// <param name="path">The file path of the alternate version.</param>
        /// <param name="expectedVideoType">The expected concrete type (same as the primary video).</param>
        /// <param name="parent">The parent folder.</param>
        /// <param name="collectionType">The collection type of the library.</param>
        /// <returns>A correctly-typed Video, or null if resolution fails.</returns>
        Video? ResolveAlternateVersion(
            string path,
            Type expectedVideoType,
            Folder? parent,
            CollectionType? collectionType);

        /// <summary>
        /// Gets the item by id, as T, and validates user access.
        /// </summary>
        /// <param name="id">The item id.</param>
        /// <param name="userId">The user id to validate against. Empty validates nothing; an id that names no user sees nothing.</param>
        /// <typeparam name="T">The type of item.</typeparam>
        /// <returns>The item if found.</returns>
        public T? GetItemById<T>(Guid id, Guid userId)
            where T : BaseItem;

        /// <summary>
        /// Gets the item by id, as T, and validates user access.
        /// </summary>
        /// <param name="id">The item id.</param>
        /// <param name="user">The user to validate against.</param>
        /// <typeparam name="T">The type of item.</typeparam>
        /// <returns>The item if found.</returns>
        public T? GetItemById<T>(Guid id, User? user)
            where T : BaseItem;

        /// <summary>
        /// Gets the IDs of local alternate versions for a video.
        /// Local alternate versions are alternate quality versions at different file paths.
        /// </summary>
        /// <param name="video">The video item.</param>
        /// <returns>Enumerable of alternate version item IDs.</returns>
        IEnumerable<Guid> GetLocalAlternateVersionIds(Video video);

        /// <summary>
        /// Gets the linked alternate versions for a video.
        /// Linked alternate versions are different items representing the same content (e.g., Director's Cut).
        /// </summary>
        /// <param name="video">The video item.</param>
        /// <returns>Enumerable of linked Video items.</returns>
        IEnumerable<Video> GetLinkedAlternateVersions(Video video);

        /// <summary>
        /// Adds the parts.
        /// </summary>
        /// <param name="rules">The rules.</param>
        /// <param name="resolvers">The resolvers.</param>
        /// <param name="itemComparers">The item comparers.</param>
        void AddParts(
            IEnumerable<IResolverIgnoreRule> rules,
            IEnumerable<IItemResolver> resolvers,
            IEnumerable<IBaseItemComparer> itemComparers);

        /// <summary>
        /// Gets the user root folder.
        /// </summary>
        /// <returns>UserRootFolder.</returns>
        Folder GetUserRootFolder();

        /// <summary>
        /// Retrieves the item.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <returns>BaseItem.</returns>
        BaseItem RetrieveItem(Guid id);

        /// <summary>
        /// Finds the type of the collection.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <returns>System.String.</returns>
        CollectionType? GetContentType(BaseItem item);

        /// <summary>
        /// Gets the type of the inherited content.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <returns>System.String.</returns>
        CollectionType? GetInheritedContentType(BaseItem item);

        /// <summary>
        /// Gets the type of the configured content.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <returns>System.String.</returns>
        CollectionType? GetConfiguredContentType(BaseItem item);

        /// <summary>
        /// Gets the collection folders.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <returns>The folders that contain the item.</returns>
        List<Folder> GetCollectionFolders(BaseItem item);

        /// <summary>
        /// Gets the collection folders.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <param name="allUserRootChildren">The root folders to consider.</param>
        /// <returns>The folders that contain the item.</returns>
        List<Folder> GetCollectionFolders(BaseItem item, IEnumerable<Folder> allUserRootChildren);

        /// <summary>
        /// Gets the item ids.
        /// </summary>
        /// <param name="query">The query.</param>
        /// <returns>List&lt;Guid&gt;.</returns>
        IReadOnlyList<Guid> GetItemIds(InternalItemsQuery query);

        /// <summary>
        /// Queries the items.
        /// </summary>
        /// <param name="query">The query.</param>
        /// <returns>QueryResult&lt;BaseItem&gt;.</returns>
        QueryResult<BaseItem> QueryItems(InternalItemsQuery query);

        string GetPathAfterNetworkSubstitution(string path, BaseItem? ownerItem = null);

        /// <summary>
        /// Gets the items.
        /// </summary>
        /// <param name="query">The query.</param>
        /// <returns>QueryResult&lt;BaseItem&gt;.</returns>
        IReadOnlyList<BaseItem> GetItemList(InternalItemsQuery query);

        IReadOnlyList<BaseItem> GetItemList(InternalItemsQuery query, bool allowExternalContent);

        /// <summary>
        /// Gets the items.
        /// </summary>
        /// <param name="query">The query to use.</param>
        /// <param name="parents">Items to use for query.</param>
        /// <returns>List of items.</returns>
        IReadOnlyList<BaseItem> GetItemList(InternalItemsQuery query, List<BaseItem> parents);

        /// <summary>
        /// Gets the TVShow/Album items for Latest api.
        /// </summary>
        /// <param name="query">The query to use.</param>
        /// <param name="parents">Items to use for query.</param>
        /// <param name="collectionType">Collection Type.</param>
        /// <returns>List of items.</returns>
        IReadOnlyList<BaseItem> GetLatestItemList(InternalItemsQuery query, IReadOnlyList<BaseItem> parents, CollectionType collectionType);

        /// <summary>
        /// Gets the list of series presentation keys for next up.
        /// </summary>
        /// <param name="query">The query to use.</param>
        /// <param name="parents">Items to use for query.</param>
        /// <param name="dateCutoff">The minimum date for a series to have been most recently watched.</param>
        /// <returns>List of series presentation keys.</returns>
        IReadOnlyList<string> GetNextUpSeriesKeys(InternalItemsQuery query, IReadOnlyCollection<BaseItem> parents, DateTime dateCutoff);

        /// <summary>
        /// Gets next up episodes for multiple series in a single batched query.
        /// </summary>
        /// <param name="query">The query filter.</param>
        /// <param name="seriesKeys">The series presentation unique keys to query.</param>
        /// <param name="includeSpecials">Whether to include specials for aired episode order sorting.</param>
        /// <param name="includeWatchedForRewatching">Whether to include watched episodes for rewatching mode.</param>
        /// <returns>A dictionary mapping series key to batch result.</returns>
        IReadOnlyDictionary<string, Tesserafin.Controller.Persistence.NextUpEpisodeBatchResult> GetNextUpEpisodesBatch(
            InternalItemsQuery query,
            IReadOnlyList<string> seriesKeys,
            bool includeSpecials,
            bool includeWatchedForRewatching);

        /// <summary>
        /// Gets the items result.
        /// </summary>
        /// <param name="query">The query.</param>
        /// <returns>QueryResult&lt;BaseItem&gt;.</returns>
        QueryResult<BaseItem> GetItemsResult(InternalItemsQuery query);

        QueryResult<(BaseItem Item, ItemCounts ItemCounts)> GetGenres(InternalItemsQuery query);

        QueryResult<(BaseItem Item, ItemCounts ItemCounts)> GetMusicGenres(InternalItemsQuery query);

        QueryResult<(BaseItem Item, ItemCounts ItemCounts)> GetStudios(InternalItemsQuery query);

        QueryResult<(BaseItem Item, ItemCounts ItemCounts)> GetArtists(InternalItemsQuery query);

        IReadOnlyDictionary<string, MusicArtist[]> GetArtists(IReadOnlyList<string> names);

        QueryResult<(BaseItem Item, ItemCounts ItemCounts)> GetAlbumArtists(InternalItemsQuery query);

        QueryResult<(BaseItem Item, ItemCounts ItemCounts)> GetAllArtists(InternalItemsQuery query);

        int GetCount(InternalItemsQuery query);

        ItemCounts GetItemCounts(InternalItemsQuery query);

        /// <summary>
        /// Gets item counts for a "by-name" item using an optimized query path.
        /// </summary>
        /// <param name="kind">The kind of the name item.</param>
        /// <param name="id">The ID of the name item.</param>
        /// <param name="relatedItemKinds">The item kinds to count.</param>
        /// <param name="user">The user for access filtering.</param>
        /// <returns>The item counts grouped by type.</returns>
        ItemCounts GetItemCountsForNameItem(BaseItemKind kind, Guid id, BaseItemKind[] relatedItemKinds, User? user);

        /// <summary>
        /// Configures the query with user access settings including TopParentIds for library access.
        /// Call this before passing a query to methods that need user access filtering.
        /// </summary>
        /// <param name="query">The query to configure.</param>
        /// <param name="user">The user to configure access for.</param>
        void ConfigureUserAccess(InternalItemsQuery query, User user);

        BaseItem GetParentItem(Guid? parentId, Guid? userId);

        /// <summary>
        /// Gets legacy query filters for filtering UI.
        /// </summary>
        /// <param name="query">The query filter.</param>
        /// <returns>Aggregated filter values.</returns>
        QueryFiltersLegacy GetQueryFiltersLegacy(InternalItemsQuery query);
    }
}
