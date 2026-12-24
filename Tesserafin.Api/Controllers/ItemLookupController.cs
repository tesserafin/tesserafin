using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Tesserafin.Api.Extensions;
using Tesserafin.Common.Api;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Providers;
using Tesserafin.Data.Enums;
using Tesserafin.Extensions;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.IO;
using Tesserafin.Model.Providers;

namespace Tesserafin.Api.Controllers;

/// <summary>
/// Item lookup controller.
/// </summary>
[Route("")]
[Authorize]
public class ItemLookupController : BaseTesserafinApiController
{
    private readonly IProviderManager _providerManager;
    private readonly IRemoteSearchManager _remoteSearch;
    private readonly IFileSystem _fileSystem;
    private readonly ILibraryManager _libraryManager;
    private readonly IItemWriteCommands _itemWrites;
    private readonly ILogger<ItemLookupController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ItemLookupController"/> class.
    /// </summary>
    /// <param name="providerManager">Instance of the <see cref="IProviderManager"/> interface.</param>
    /// <param name="remoteSearch">Instance of the <see cref="IRemoteSearchManager"/> interface.</param>
    /// <param name="fileSystem">Instance of the <see cref="IFileSystem"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="itemWrites">The item write commands.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{ItemLookupController}"/> interface.</param>
    public ItemLookupController(
        IProviderManager providerManager,
        IRemoteSearchManager remoteSearch,
        IFileSystem fileSystem,
        ILibraryManager libraryManager,
        IItemWriteCommands itemWrites,
        ILogger<ItemLookupController> logger)
    {
        _providerManager = providerManager;
        _remoteSearch = remoteSearch;
        _fileSystem = fileSystem;
        _libraryManager = libraryManager;
        _itemWrites = itemWrites;
        _logger = logger;
    }

    /// <summary>
    /// Get the item's external id info.
    /// </summary>
    /// <param name="itemId">Item id.</param>
    /// <response code="200">External id info retrieved.</response>
    /// <response code="404">Item not found.</response>
    /// <returns>List of external id info.</returns>
    [HttpGet("Items/{itemId}/ExternalIdInfos")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<IEnumerable<ExternalIdInfo>> GetExternalIdInfos([FromRoute, Required] Guid itemId)
    {
        var item = _libraryManager.GetItemById<BaseItem>(itemId, User.GetUserId());
        if (item is null)
        {
            return NotFound();
        }

        return Ok(_providerManager.GetExternalIdInfos(item));
    }

    /// <summary>
    /// Get movie remote search.
    /// </summary>
    /// <param name="query">Remote search query.</param>
    /// <response code="200">Movie remote search executed.</response>
    /// <returns>
    /// A <see cref="Task" /> that represents the asynchronous operation to get the remote search results.
    /// The task result contains an <see cref="OkResult"/> containing the list of remote search results.
    /// </returns>
    [HttpPost("Items/RemoteSearch/Movie")]
    public async Task<ActionResult<IEnumerable<RemoteSearchResult>>> GetMovieRemoteSearchResults([FromBody, Required] RemoteSearchQuery<MovieInfo> query)
    {
        var results = await _providerManager.GetRemoteSearchResults<Movie, MovieInfo>(query, CancellationToken.None)
            .ConfigureAwait(false);
        return Ok(results);
    }

    /// <summary>
    /// Get trailer remote search.
    /// </summary>
    /// <param name="query">Remote search query.</param>
    /// <response code="200">Trailer remote search executed.</response>
    /// <returns>
    /// A <see cref="Task" /> that represents the asynchronous operation to get the remote search results.
    /// The task result contains an <see cref="OkResult"/> containing the list of remote search results.
    /// </returns>
    [HttpPost("Items/RemoteSearch/Trailer")]
    public async Task<ActionResult<IEnumerable<RemoteSearchResult>>> GetTrailerRemoteSearchResults([FromBody, Required] RemoteSearchQuery<TrailerInfo> query)
    {
        var results = await _providerManager.GetRemoteSearchResults<Trailer, TrailerInfo>(query, CancellationToken.None)
            .ConfigureAwait(false);
        return Ok(results);
    }

    /// <summary>
    /// Get music video remote search.
    /// </summary>
    /// <param name="query">Remote search query.</param>
    /// <response code="200">Music video remote search executed.</response>
    /// <returns>
    /// A <see cref="Task" /> that represents the asynchronous operation to get the remote search results.
    /// The task result contains an <see cref="OkResult"/> containing the list of remote search results.
    /// </returns>
    [HttpPost("Items/RemoteSearch/MusicVideo")]
    public async Task<ActionResult<IEnumerable<RemoteSearchResult>>> GetMusicVideoRemoteSearchResults([FromBody, Required] RemoteSearchQuery<MusicVideoInfo> query)
    {
        var results = await _providerManager.GetRemoteSearchResults<MusicVideo, MusicVideoInfo>(query, CancellationToken.None)
            .ConfigureAwait(false);
        return Ok(results);
    }

    /// <summary>
    /// Get series remote search.
    /// </summary>
    /// <param name="query">Remote search query.</param>
    /// <response code="200">Series remote search executed.</response>
    /// <returns>
    /// A <see cref="Task" /> that represents the asynchronous operation to get the remote search results.
    /// The task result contains an <see cref="OkResult"/> containing the list of remote search results.
    /// </returns>
    [HttpPost("Items/RemoteSearch/Series")]
    [Obsolete("Use Items/RemoteSearch/SeriesMatches")]
    public async Task<ActionResult<IEnumerable<RemoteSearchResult>>> GetSeriesRemoteSearchResults([FromBody, Required] RemoteSearchQuery<SeriesInfo> query)
    {
        var results = await _providerManager.GetRemoteSearchResults<Series, SeriesInfo>(query, CancellationToken.None)
            .ConfigureAwait(false);
        return Ok(results);
    }

    /// <summary>
    /// Search the providers of a series, and report what each of them answered.
    /// </summary>
    /// <param name="query">Remote search query.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">Series searched. A provider that failed is listed with its state.</response>
    /// <returns>The matches, and the state of every provider.</returns>
    [HttpPost("Items/RemoteSearch/SeriesMatches")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<RemoteSearchResponse>> SearchSeriesMatches(
        [FromBody, Required] RemoteSearchQuery<SeriesInfo> query,
        CancellationToken cancellationToken)
        => await _remoteSearch.SearchAsync<Series, SeriesInfo>(query, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Get box set remote search.
    /// </summary>
    /// <param name="query">Remote search query.</param>
    /// <response code="200">Box set remote search executed.</response>
    /// <returns>
    /// A <see cref="Task" /> that represents the asynchronous operation to get the remote search results.
    /// The task result contains an <see cref="OkResult"/> containing the list of remote search results.
    /// </returns>
    [HttpPost("Items/RemoteSearch/BoxSet")]
    public async Task<ActionResult<IEnumerable<RemoteSearchResult>>> GetBoxSetRemoteSearchResults([FromBody, Required] RemoteSearchQuery<BoxSetInfo> query)
    {
        var results = await _providerManager.GetRemoteSearchResults<BoxSet, BoxSetInfo>(query, CancellationToken.None)
            .ConfigureAwait(false);
        return Ok(results);
    }

    /// <summary>
    /// Get music artist remote search.
    /// </summary>
    /// <param name="query">Remote search query.</param>
    /// <response code="200">Music artist remote search executed.</response>
    /// <returns>
    /// A <see cref="Task" /> that represents the asynchronous operation to get the remote search results.
    /// The task result contains an <see cref="OkResult"/> containing the list of remote search results.
    /// </returns>
    [HttpPost("Items/RemoteSearch/MusicArtist")]
    public async Task<ActionResult<IEnumerable<RemoteSearchResult>>> GetMusicArtistRemoteSearchResults([FromBody, Required] RemoteSearchQuery<ArtistInfo> query)
    {
        var results = await _providerManager.GetRemoteSearchResults<MusicArtist, ArtistInfo>(query, CancellationToken.None)
            .ConfigureAwait(false);
        return Ok(results);
    }

    /// <summary>
    /// Get music album remote search.
    /// </summary>
    /// <param name="query">Remote search query.</param>
    /// <response code="200">Music album remote search executed.</response>
    /// <returns>
    /// A <see cref="Task" /> that represents the asynchronous operation to get the remote search results.
    /// The task result contains an <see cref="OkResult"/> containing the list of remote search results.
    /// </returns>
    [HttpPost("Items/RemoteSearch/MusicAlbum")]
    public async Task<ActionResult<IEnumerable<RemoteSearchResult>>> GetMusicAlbumRemoteSearchResults([FromBody, Required] RemoteSearchQuery<AlbumInfo> query)
    {
        var results = await _providerManager.GetRemoteSearchResults<MusicAlbum, AlbumInfo>(query, CancellationToken.None)
            .ConfigureAwait(false);
        return Ok(results);
    }

    /// <summary>
    /// Get person remote search.
    /// </summary>
    /// <param name="query">Remote search query.</param>
    /// <response code="200">Person remote search executed.</response>
    /// <returns>
    /// A <see cref="Task" /> that represents the asynchronous operation to get the remote search results.
    /// The task result contains an <see cref="OkResult"/> containing the list of remote search results.
    /// </returns>
    [HttpPost("Items/RemoteSearch/Person")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult<IEnumerable<RemoteSearchResult>>> GetPersonRemoteSearchResults([FromBody, Required] RemoteSearchQuery<PersonLookupInfo> query)
    {
        var results = await _providerManager.GetRemoteSearchResults<Person, PersonLookupInfo>(query, CancellationToken.None)
            .ConfigureAwait(false);
        return Ok(results);
    }

    /// <summary>
    /// Get book remote search.
    /// </summary>
    /// <param name="query">Remote search query.</param>
    /// <response code="200">Book remote search executed.</response>
    /// <returns>
    /// A <see cref="Task" /> that represents the asynchronous operation to get the remote search results.
    /// The task result contains an <see cref="OkResult"/> containing the list of remote search results.
    /// </returns>
    [HttpPost("Items/RemoteSearch/Book")]
    public async Task<ActionResult<IEnumerable<RemoteSearchResult>>> GetBookRemoteSearchResults([FromBody, Required] RemoteSearchQuery<BookInfo> query)
    {
        var results = await _providerManager.GetRemoteSearchResults<Book, BookInfo>(query, CancellationToken.None)
            .ConfigureAwait(false);
        return Ok(results);
    }

    /// <summary>
    /// Preview a proposed series match against a sample of local episodes.
    /// </summary>
    /// <param name="itemId">The series item identifier.</param>
    /// <param name="searchResult">The proposed series identity from remote search.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The current identity and sample episode mappings.</returns>
    [HttpPost("Items/RemoteSearch/PreviewSeries/{itemId}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SeriesIdentificationPreview>> PreviewSeriesIdentification(
        [FromRoute, Required] Guid itemId,
        [FromBody, Required] RemoteSearchResult searchResult,
        CancellationToken cancellationToken)
    {
        if (_libraryManager.GetItemById<BaseItem>(itemId, User.GetUserId()) is not Series series)
        {
            return NotFound();
        }

        if (string.IsNullOrWhiteSpace(searchResult.SearchProviderName) || searchResult.ProviderIds is not { Count: > 0 })
        {
            return BadRequest("Select a series from the catalogue results.");
        }

        var revision = series.DateLastSaved;
        var currentName = series.Name;
        var currentIds = new Dictionary<string, string>(series.ProviderIds, StringComparer.OrdinalIgnoreCase);
        var episodes = _libraryManager.GetItemList(new InternalItemsQuery
        {
            AncestorIds = [series.Id],
            SeriesPresentationUniqueKey = series.GetPresentationUniqueKey(),
            IncludeItemTypes = [BaseItemKind.Episode],
            IsMissing = false,
            OrderBy = [(ItemSortBy.ParentIndexNumber, SortOrder.Ascending), (ItemSortBy.IndexNumber, SortOrder.Ascending)],
            Limit = 6
        }).OfType<Episode>()
            .Where(episode => _libraryManager.GetItemById<Episode>(episode.Id, User.GetUserId()) is not null)
            .ToList();

        var mappings = new List<SeriesIdentificationEpisode>(episodes.Count);
        foreach (var episode in episodes)
        {
            var seasonNumber = episode.ParentIndexNumber;
            var episodeNumber = episode.IndexNumber;
            var status = SeriesIdentificationEpisodeStatus.Unresolved;
            string? proposedName = null;
            if (seasonNumber.HasValue && episodeNumber.HasValue)
            {
                var multipleLocalItems = episodes.Count(item =>
                    item.ParentIndexNumber == seasonNumber && item.IndexNumber == episodeNumber) > 1;
                if (multipleLocalItems || episode.IndexNumberEnd > episodeNumber)
                {
                    status = SeriesIdentificationEpisodeStatus.Ambiguous;
                }
                else
                {
                    var found = await _providerManager.GetRemoteSearchResults<Episode, EpisodeInfo>(
                        new RemoteSearchQuery<EpisodeInfo>
                        {
                            ItemId = episode.Id,
                            SearchProviderName = searchResult.SearchProviderName,
                            SearchInfo = new EpisodeInfo
                            {
                                ParentIndexNumber = seasonNumber,
                                IndexNumber = episodeNumber,
                                SeriesProviderIds = searchResult.ProviderIds,
                                SeriesDisplayOrder = series.DisplayOrder
                            }
                        },
                        cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();

                    var exactMatches = found.Where(match =>
                        match.ParentIndexNumber == seasonNumber && match.IndexNumber == episodeNumber).Take(2).ToList();
                    if (exactMatches.Count == 1)
                    {
                        proposedName = exactMatches[0].Name;
                        status = SeriesIdentificationEpisodeStatus.Matched;
                    }
                    else if (exactMatches.Count > 1)
                    {
                        status = SeriesIdentificationEpisodeStatus.Ambiguous;
                    }
                }
            }

            mappings.Add(new SeriesIdentificationEpisode(episode.Id, episode.Name, seasonNumber, episodeNumber, proposedName, status));
        }

        return new SeriesIdentificationPreview(currentName, currentIds, revision, mappings);
    }

    /// <summary>
    /// Applies search criteria to an item and refreshes metadata.
    /// </summary>
    /// <param name="itemId">Item id.</param>
    /// <param name="searchResult">The remote search result.</param>
    /// <param name="replaceAllImages">Whether to replace the item's artwork.</param>
    /// <param name="replaceExistingMetadata">Whether to replace existing metadata fields. Defaults to false for series.</param>
    /// <param name="expectedRevision">The revision returned by the series match preview.</param>
    /// <response code="204">Item metadata refreshed.</response>
    /// <response code="404">Item not found.</response>
    /// <returns>
    /// A <see cref="Task" /> that represents the asynchronous operation to get the remote search results.
    /// The task result contains an <see cref="NoContentResult"/>.
    /// </returns>
    [HttpPost("Items/RemoteSearch/Apply/{itemId}")]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> ApplySearchCriteria(
        [FromRoute, Required] Guid itemId,
        [FromBody, Required] RemoteSearchResult searchResult,
        [FromQuery] bool replaceAllImages = true,
        [FromQuery] bool? replaceExistingMetadata = null,
        [FromQuery] DateTime? expectedRevision = null)
    {
        var item = _libraryManager.GetItemById<BaseItem>(itemId, User.GetUserId());
        if (item is null)
        {
            return NotFound();
        }

        if (expectedRevision.HasValue && item.DateLastSaved != expectedRevision.Value)
        {
            return Conflict("The item changed after this preview. Preview the match again.");
        }

        var replaceMetadata = replaceExistingMetadata ?? item is not Series;

        // Issue #203 (alert #32): the shipped file sink renders `{Message}` without `j`, so a
        // destructured dictionary would print the caller's CR/LF raw. JSON escapes them.
        _logger.LogInformation(
            "Setting provider id's to item {ItemId}-{ItemName}: {ProviderIds}",
            item.Id,
            item.Name.ToSingleLogLine(),
            JsonSerializer.Serialize(searchResult.ProviderIds, JsonDefaults.Options).ToSingleLogLine());

        item.ProviderIds = searchResult.ProviderIds;
        if (item is Series && !replaceMetadata && !replaceAllImages)
        {
            await _itemWrites.UpdateItemAsync(item, null, ItemUpdateType.MetadataEdit, HttpContext.RequestAborted).ConfigureAwait(false);
            return NoContent();
        }

        var options = new MetadataRefreshOptions(new DirectoryService(_fileSystem))
        {
            MetadataRefreshMode = replaceMetadata ? MetadataRefreshMode.FullRefresh : MetadataRefreshMode.None,
            // Without ReplaceAllImages, only the images the item lacks are fetched.
            ImageRefreshMode = MetadataRefreshMode.FullRefresh,
            ForceSave = true,
            ReplaceAllMetadata = replaceMetadata,
            ReplaceAllImages = replaceAllImages,
            SearchResult = replaceMetadata ? searchResult : null,
            RemoveOldMetadata = replaceMetadata
        };
        if (item is Series)
        {
            await _providerManager.RefreshSingleItem(item, options, HttpContext.RequestAborted).ConfigureAwait(false);
            if (replaceMetadata)
            {
                // The episodes follow in the background: a long series would hold the request for minutes.
                _providerManager.QueueRefresh(item.Id, new MetadataRefreshOptions(options) { SearchResult = null }, RefreshPriority.High);
            }
        }
        else
        {
            await _providerManager.RefreshFullItem(item, options, CancellationToken.None).ConfigureAwait(false);
        }

        return NoContent();
    }
}
