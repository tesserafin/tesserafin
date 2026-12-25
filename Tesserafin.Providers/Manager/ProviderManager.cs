using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller;
using Tesserafin.Controller.BaseItemManager;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Dto;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Lyrics;
using Tesserafin.Controller.MediaSegments;
using Tesserafin.Controller.Persistence;
using Tesserafin.Controller.Providers;
using Tesserafin.Controller.Subtitles;
using Tesserafin.Data.Enums;
using Tesserafin.Extensions;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;
using Tesserafin.Model.Extensions;
using Tesserafin.Model.IO;
using Tesserafin.Model.Providers;
using TMDbLib.Objects.Exceptions;
using Book = Tesserafin.Controller.Entities.Book;
using Episode = Tesserafin.Controller.Entities.TV.Episode;
using Movie = Tesserafin.Controller.Entities.Movies.Movie;
using MusicAlbum = Tesserafin.Controller.Entities.Audio.MusicAlbum;
using Season = Tesserafin.Controller.Entities.TV.Season;
using Series = Tesserafin.Controller.Entities.TV.Series;

namespace Tesserafin.Providers.Manager
{
    /// <summary>
    /// Class ProviderManager.
    /// </summary>
    public class ProviderManager : IProviderManager, IRemoteSearchManager, IDisposable
    {
        private readonly IFolderValidationServices _validation;
        private readonly IItemWriteCommands _writes;
        private readonly IItemMetadataExporter _metadataExporter;
        private readonly IItemImageService _images;
        private readonly IRemoteImageSource _remoteImages;
        private readonly IItemDeletionCommands _deletions;
        private readonly ILibraryOptionsStore _libraryOptions;
        private readonly Lock _refreshQueueLock = new();
        private readonly ILogger<ProviderManager> _logger;
        private readonly ILibraryMonitor _libraryMonitor;
        private readonly IFileSystem _fileSystem;
        private readonly IServerApplicationPaths _appPaths;
        private readonly ILibraryItemOptions _itemOptions;
        private readonly IItemRepository _itemRepository;
        private readonly IItemReadServices _itemReads;
        private readonly IItemLookupService _itemLookup;
        private readonly ILibraryScanCoordinator _scans;
        private readonly ISubtitleManager _subtitleManager;
        private readonly ILyricManager _lyricManager;
        private readonly IServerConfigurationManager _configurationManager;
        private readonly IBaseItemManager _baseItemManager;
        private readonly CancellationTokenSource _disposeCancellationTokenSource = new();
        private readonly PriorityQueue<(Guid ItemId, MetadataRefreshOptions RefreshOptions), RefreshPriority> _refreshQueue = new();
        private readonly IMediaSegmentManager _mediaSegmentManager;
        private readonly ISimilarItemsManager _similarItemsManager;

        /// <summary>
        /// Cache for ordered metadata providers per library/item type combination.
        /// Key: (LibraryPath, ItemTypeName, IncludeDisabled, ForceEnableInternetMetadata).
        /// Value: Array of ordered metadata providers (before per-item filtering).
        /// </summary>
        private readonly ConcurrentDictionary<MetadataProviderCacheKey, IMetadataProvider[]> _metadataProviderCache = new();

        private IImageProvider[] _imageProviders = [];
        private IMetadataService[] _metadataServices = [];
        private IMetadataProvider[] _metadataProviders = [];
        private IExternalId[] _externalIds = [];
        private IExternalUrlProvider[] _externalUrlProviders = [];
        private bool _isProcessingRefreshQueue;
        private bool _disposed;

        /// <summary>
        /// Initializes a new instance of the <see cref="ProviderManager"/> class.
        /// </summary>
        /// <param name="writes">Explicit item write/resolution ownership.</param>
        /// <param name="metadataExporter">Metadata saver selection and execution.</param>
        /// <param name="images">Explicit image preparation and commit lifecycle.</param>
        /// <param name="deletions">Item deletion operations.</param>
        /// <param name="validation">The services folder validation runs with.</param>
        /// <param name="libraryOptions">The persisted library options, whose updates invalidate cached provider choices.</param>
        /// <param name="httpClientFactory">The Http client factory.</param>
        /// <param name="subtitleManager">The subtitle manager.</param>
        /// <param name="configurationManager">The configuration manager.</param>
        /// <param name="libraryMonitor">The library monitor.</param>
        /// <param name="logger">The logger.</param>
        /// <param name="fileSystem">The filesystem.</param>
        /// <param name="appPaths">The server application paths.</param>
        /// <param name="scans">Library scan scheduling and state.</param>
        /// <param name="itemOptions">Effective library options for provider selection.</param>
        /// <param name="itemRepository">Catalogue reads for album refresh.</param>
        /// <param name="itemLookup">Catalogue identity and hierarchy lookup.</param>
        /// <param name="baseItemManager">The BaseItem manager.</param>
        /// <param name="lyricManager">The lyric manager.</param>
        /// <param name="remoteImages">The image-only HTTP source.</param>
        /// <param name="mediaSegmentManager">The media segment manager.</param>
        /// <param name="similarItemsManager">The similar items manager.</param>
        /// <param name="itemReads">The catalogue context for an item entering metadata refresh.</param>
        public ProviderManager(
            IItemWriteCommands writes,
            IItemMetadataExporter metadataExporter,
            IItemImageService images,
            IItemDeletionCommands deletions,
            IFolderValidationServices validation,
            ILibraryOptionsStore libraryOptions,
            IHttpClientFactory httpClientFactory,
            ISubtitleManager subtitleManager,
            IServerConfigurationManager configurationManager,
            ILibraryMonitor libraryMonitor,
            ILogger<ProviderManager> logger,
            IFileSystem fileSystem,
            IServerApplicationPaths appPaths,
            ILibraryItemOptions itemOptions,
            IItemRepository itemRepository,
            IItemLookupService itemLookup,
            ILibraryScanCoordinator scans,
            IBaseItemManager baseItemManager,
            ILyricManager lyricManager,
            IRemoteImageSource remoteImages,
            IMediaSegmentManager mediaSegmentManager,
            ISimilarItemsManager similarItemsManager,
            IItemReadServices itemReads)
        {
            _validation = validation;
            _writes = writes;
            _metadataExporter = metadataExporter;
            _images = images;
            _deletions = deletions;
            _libraryOptions = libraryOptions;
            _logger = logger;
            _configurationManager = configurationManager;
            _libraryMonitor = libraryMonitor;
            _fileSystem = fileSystem;
            _appPaths = appPaths;
            _itemOptions = itemOptions;
            _itemRepository = itemRepository;
            _itemReads = itemReads;
            _itemLookup = itemLookup;
            _scans = scans;
            _subtitleManager = subtitleManager;
            _baseItemManager = baseItemManager;
            _lyricManager = lyricManager;
            _remoteImages = remoteImages;
            _mediaSegmentManager = mediaSegmentManager;
            _similarItemsManager = similarItemsManager;

            _libraryOptions.Updated += OnLibraryOptionsUpdated;
        }

        /// <inheritdoc/>
        public void AddParts(
            IEnumerable<IImageProvider> imageProviders,
            IEnumerable<IMetadataService> metadataServices,
            IEnumerable<IMetadataProvider> metadataProviders,
            IEnumerable<IExternalId> externalIds,
            IEnumerable<IExternalUrlProvider> externalUrlProviders)
        {
            _imageProviders = imageProviders.ToArray();
            _metadataServices = metadataServices.OrderBy(i => i.Order).ToArray();
            _metadataProviders = metadataProviders.ToArray();
            _externalIds = externalIds.OrderBy(i => i.ProviderName).ToArray();
            _externalUrlProviders = externalUrlProviders.OrderBy(i => i.Name).ToArray();
        }

        /// <inheritdoc />
        public async Task<ItemUpdateType> RefreshItemAsync(BaseItem item, MetadataRefreshOptions options, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(item);
            ArgumentNullException.ThrowIfNull(options);

            var requiresSave = false;

            if (item.IsFileProtocol && item.SupportsOwnedItems)
            {
                try
                {
                    requiresSave = await item.RefreshOwnedItemsAsync(_deletions, _writes, this, options, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error refreshing owned items for {Path}", item.Path ?? item.Name);
                }
            }

            var refreshOptions = requiresSave
                ? new MetadataRefreshOptions(options) { ForceSave = true }
                : options;

            return await RefreshSingleItem(item, refreshOptions, cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<ItemUpdateType> RefreshSingleItem(BaseItem item, MetadataRefreshOptions options, CancellationToken cancellationToken)
        {
            item.ReadServices ??= _itemReads;

            var type = item.GetType();

            var service = _metadataServices.FirstOrDefault(current => current.CanRefreshPrimary(type))
                ?? _metadataServices.FirstOrDefault(current => current.CanRefresh(item));

            if (service is null)
            {
                _logger.LogError("Unable to find a metadata service for item of type {TypeName}", type.Name);
                return ItemUpdateType.None;
            }

            var updateType = await service.RefreshMetadata(item, options, cancellationToken).ConfigureAwait(false);

            // Only now: the refresh is what finds the images of a new item.
            if (item.ImageInfos.Length > 0)
            {
                var images = await _images.PrepareRefreshAsync(item, false, true, cancellationToken).ConfigureAwait(false);
                await using (images.ConfigureAwait(false))
                {
                    await images.CommitAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            return updateType;
        }

        /// <inheritdoc/>
        public async Task SaveImage(BaseItem item, string url, ImageType type, int? imageIndex, CancellationToken cancellationToken)
        {
            var image = await _remoteImages.GetAsync(url, cancellationToken).ConfigureAwait(false);
            using var stream = new MemoryStream(image.Bytes.ToArray(), false);
            await SaveImage(item, stream, image.ContentType, type, imageIndex, cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public Task SaveImage(BaseItem item, Stream source, string mimeType, ImageType type, int? imageIndex, CancellationToken cancellationToken)
        {
            return new ImageSaver(_configurationManager, _libraryMonitor, _fileSystem, _logger).SaveImage(item, source, mimeType, type, imageIndex, cancellationToken);
        }

        /// <inheritdoc/>
        public async Task SaveImage(BaseItem item, string source, string mimeType, ImageType type, int? imageIndex, bool? saveLocallyWithMedia, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(source))
            {
                throw new ArgumentNullException(nameof(source));
            }

            try
            {
                var fileStream = AsyncFile.OpenRead(source);
                await new ImageSaver(_configurationManager, _libraryMonitor, _fileSystem, _logger)
                    .SaveImage(item, fileStream, mimeType, type, imageIndex, saveLocallyWithMedia, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    File.Delete(source);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Source file {Source} not found or in use, skip removing", source);
                }
            }
        }

        /// <inheritdoc/>
        public Task SaveImage(Stream source, string mimeType, string path)
        {
            return new ImageSaver(_configurationManager, _libraryMonitor, _fileSystem, _logger)
                .SaveImage(source, path);
        }

        /// <inheritdoc/>
        public async Task<IEnumerable<RemoteImageInfo>> GetAvailableRemoteImages(BaseItem item, RemoteImageQuery query, CancellationToken cancellationToken)
        {
            var providers = GetRemoteImageProviders(item, query.IncludeDisabledProviders);

            if (!string.IsNullOrEmpty(query.ProviderName))
            {
                var providerName = query.ProviderName;

                providers = providers.Where(i => string.Equals(i.Name, providerName, StringComparison.OrdinalIgnoreCase));
            }

            if (query.ImageType is not null)
            {
                providers = providers.Where(i => i.GetSupportedImages(item).Contains(query.ImageType.Value));
            }

            var preferredLanguage = item.GetPreferredMetadataLanguage();

            var tasks = providers.Select(i => GetImages(item, i, preferredLanguage, query.IncludeAllLanguages, cancellationToken, query.ImageType));

            var results = await Task.WhenAll(tasks).ConfigureAwait(false);

            return results.SelectMany(i => i);
        }

        /// <summary>
        /// Gets the images.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <param name="provider">The provider.</param>
        /// <param name="preferredLanguage">The preferred language.</param>
        /// <param name="includeAllLanguages">Whether to include all languages in results.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <param name="type">The type.</param>
        /// <returns>Task{IEnumerable{RemoteImageInfo}}.</returns>
        private async Task<IEnumerable<RemoteImageInfo>> GetImages(
            BaseItem item,
            IRemoteImageProvider provider,
            string preferredLanguage,
            bool includeAllLanguages,
            CancellationToken cancellationToken,
            ImageType? type = null)
        {
            bool hasPreferredLanguage = !string.IsNullOrWhiteSpace(preferredLanguage);

            try
            {
                var result = await provider.GetImages(item, cancellationToken).ConfigureAwait(false);

                if (type.HasValue)
                {
                    result = result.Where(i => i.Type == type.Value);
                }

                if (!includeAllLanguages && hasPreferredLanguage)
                {
                    // Filter out languages that do not match the preferred languages.
                    //
                    // TODO: should exception case of "en" (English) eventually be removed?
                    result = result.Where(i => string.IsNullOrWhiteSpace(i.Language) ||
                                               string.Equals(preferredLanguage, i.Language, StringComparison.OrdinalIgnoreCase) ||
                                               string.Equals(i.Language, "en", StringComparison.OrdinalIgnoreCase));
                }

                return result.OrderByLanguageDescending(preferredLanguage);
            }
            catch (OperationCanceledException)
            {
                return Enumerable.Empty<RemoteImageInfo>();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "{ProviderName} failed in GetImageInfos for type {ItemType} at {ItemPath}", provider.GetType().Name, item.GetType().Name, item.Path);
                return Enumerable.Empty<RemoteImageInfo>();
            }
        }

        /// <inheritdoc/>
        public IEnumerable<ImageProviderInfo> GetRemoteImageProviderInfo(BaseItem item)
        {
            return GetRemoteImageProviders(item, true).Select(i => new ImageProviderInfo(i.Name, i.GetSupportedImages(item).ToArray()));
        }

        private IEnumerable<IRemoteImageProvider> GetRemoteImageProviders(BaseItem item, bool includeDisabled)
        {
            var options = GetMetadataOptions(item);
            var libraryOptions = _itemOptions.GetLibraryOptions(item);

            return GetImageProvidersInternal(
                item,
                libraryOptions,
                options,
                new ImageRefreshOptions(new DirectoryService(_fileSystem)),
                includeDisabled).OfType<IRemoteImageProvider>();
        }

        /// <inheritdoc/>
        public IEnumerable<IImageProvider> GetImageProviders(BaseItem item, ImageRefreshOptions refreshOptions)
        {
            return GetImageProvidersInternal(item, _itemOptions.GetLibraryOptions(item), GetMetadataOptions(item), refreshOptions, false);
        }

        private IEnumerable<IImageProvider> GetImageProvidersInternal(BaseItem item, LibraryOptions libraryOptions, MetadataOptions options, ImageRefreshOptions refreshOptions, bool includeDisabled)
        {
            var typeOptions = libraryOptions.GetTypeOptions(item.GetType().Name);
            var fetcherOrder = typeOptions?.ImageFetcherOrder ?? options.ImageFetcherOrder;

            return _imageProviders.Where(i => CanRefreshImages(i, item, typeOptions, refreshOptions, includeDisabled))
                .OrderBy(i => GetConfiguredOrder(fetcherOrder, i.Name))
                .ThenBy(GetDefaultOrder);
        }

        private bool CanRefreshImages(
            IImageProvider provider,
            BaseItem item,
            TypeOptions? libraryTypeOptions,
            ImageRefreshOptions refreshOptions,
            bool includeDisabled)
        {
            try
            {
                if (!provider.Supports(item))
                {
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "{ProviderName} failed in Supports for type {ItemType} at {ItemPath}", provider.GetType().Name, item.GetType().Name, item.Path);
                return false;
            }

            if (includeDisabled || provider is ILocalImageProvider)
            {
                return true;
            }

            if (item.IsLocked && refreshOptions.ImageRefreshMode != MetadataRefreshMode.FullRefresh)
            {
                return false;
            }

            var isEnabled = _baseItemManager.IsImageFetcherEnabled(item, libraryTypeOptions, provider.Name);
            return provider is not IRemoteImageProvider
                ? isEnabled
                : IsOnlineSourceEnabled(item, libraryTypeOptions, type => type.ImageFetchers.Contains(provider.Name, StringComparer.OrdinalIgnoreCase), isEnabled);
        }

        /// <inheritdoc />
        public IEnumerable<IMetadataProvider<T>> GetMetadataProviders<T>(BaseItem item, LibraryOptions libraryOptions)
            where T : BaseItem
        {
            var globalMetadataOptions = GetMetadataOptions(item);
            var libraryPath = GetLibraryPathForItem(item);

            return GetMetadataProvidersInternal<T>(item, libraryOptions, globalMetadataOptions, false, false, libraryPath);
        }

        /// <summary>
        /// Gets metadata providers for the specified item.
        /// </summary>
        /// <typeparam name="T">The item type.</typeparam>
        /// <param name="item">The item.</param>
        /// <param name="libraryOptions">The library options.</param>
        /// <param name="includeDisabled">Whether to include disabled providers.</param>
        /// <returns>The metadata providers.</returns>
        public IEnumerable<IMetadataProvider<T>> GetMetadataProviders<T>(BaseItem item, LibraryOptions libraryOptions, bool includeDisabled)
            where T : BaseItem
        {
            var globalMetadataOptions = GetMetadataOptions(item);
            var libraryPath = GetLibraryPathForItem(item);

            return GetMetadataProvidersInternal<T>(item, libraryOptions, globalMetadataOptions, includeDisabled, false, libraryPath);
        }

        private string GetLibraryPathForItem(BaseItem item)
        {
            if (item is CollectionFolder collectionFolder)
            {
                return collectionFolder.Path ?? string.Empty;
            }

            var topParent = item.IsTopParentVia(_itemLookup)
                ? item
                : item.GetParents(_itemLookup).FirstOrDefault(parent => parent.IsTopParentVia(_itemLookup));
            return topParent?.Path ?? string.Empty;
        }

        /// <inheritdoc />
        public IEnumerable<IMetadataSaver> GetMetadataSavers(BaseItem item, LibraryOptions libraryOptions)
        {
            return _metadataExporter.GetSavers(item, libraryOptions, ItemUpdateType.MetadataEdit, false);
        }

        private IEnumerable<IMetadataProvider<T>> GetMetadataProvidersInternal<T>(BaseItem item, LibraryOptions libraryOptions, MetadataOptions globalMetadataOptions, bool includeDisabled, bool forceEnableInternetMetadata, string libraryPath)
            where T : BaseItem
        {
            var typeOptions = libraryOptions.GetTypeOptions(item.GetType().Name);

            var orderedProviders = GetOrCreateOrderedProviders<T>(item.GetType().Name, libraryOptions, globalMetadataOptions, includeDisabled, forceEnableInternetMetadata, libraryPath);

            return orderedProviders.Where(i => CanRefreshMetadata(i, item, typeOptions, includeDisabled, forceEnableInternetMetadata));
        }

        private IMetadataProvider<T>[] GetOrCreateOrderedProviders<T>(
            string itemTypeName,
            LibraryOptions libraryOptions,
            MetadataOptions globalMetadataOptions,
            bool includeDisabled,
            bool forceEnableInternetMetadata,
            string libraryPath)
            where T : BaseItem
        {
            var cacheKey = new MetadataProviderCacheKey(libraryPath, itemTypeName, includeDisabled, forceEnableInternetMetadata);
            if (_metadataProviderCache.TryGetValue(cacheKey, out var cachedProviders))
            {
                return cachedProviders.OfType<IMetadataProvider<T>>().ToArray();
            }

            var localMetadataReaderOrder = libraryOptions.LocalMetadataReaderOrder ?? globalMetadataOptions.LocalMetadataReaderOrder;
            var typeOptions = libraryOptions.GetTypeOptions(itemTypeName);
            var metadataFetcherOrder = typeOptions?.MetadataFetcherOrder ?? globalMetadataOptions.MetadataFetcherOrder;

            var orderedProviders = _metadataProviders.OfType<IMetadataProvider<T>>()
                .Where(i => CanRefreshMetadataForCache(i, typeOptions, includeDisabled, forceEnableInternetMetadata))
                .OrderBy(i =>
                    // local and remote providers will be interleaved in the final order
                    // only relative order within a type matters: consumers of the list filter to one or the other
                    i switch
                    {
                        ILocalMetadataProvider => GetConfiguredOrder(localMetadataReaderOrder, i.Name),
                        IRemoteMetadataProvider => GetConfiguredOrder(metadataFetcherOrder, i.Name),
                        // Default to end
                        _ => int.MaxValue
                    })
                .ThenBy(GetDefaultOrder)
                .ToArray();

            _metadataProviderCache.TryAdd(cacheKey, orderedProviders.Cast<IMetadataProvider>().ToArray());

            return orderedProviders;
        }

        private static bool CanRefreshMetadataForCache(
            IMetadataProvider provider,
            TypeOptions? libraryTypeOptions,
            bool includeDisabled,
            bool forceEnableInternetMetadata)
        {
            if (includeDisabled)
            {
                return true;
            }

            if (forceEnableInternetMetadata || provider is not IRemoteMetadataProvider)
            {
                return true;
            }

            if (libraryTypeOptions?.MetadataFetchers is { Length: > 0 } metadataFetchers)
            {
                return metadataFetchers.Contains(provider.Name, StringComparer.OrdinalIgnoreCase);
            }

            return true;
        }

        private bool CanRefreshMetadata(
            IMetadataProvider provider,
            BaseItem item,
            TypeOptions? libraryTypeOptions,
            bool includeDisabled,
            bool forceEnableInternetMetadata)
        {
            if (!item.SupportsLocalMetadata && provider is ILocalMetadataProvider)
            {
                return false;
            }

            if (!forceEnableInternetMetadata
                && provider is ILibraryOptInMetadataProvider
                && libraryTypeOptions?.MetadataFetchers.Contains(provider.Name, StringComparer.OrdinalIgnoreCase) != true)
            {
                return false;
            }

            if (includeDisabled)
            {
                return true;
            }

            // If locked only allow local providers
            if (item.IsLocked && provider is not ILocalMetadataProvider && provider is not IForcedProvider)
            {
                return false;
            }

            if (forceEnableInternetMetadata || provider is not IRemoteMetadataProvider)
            {
                return true;
            }

            return IsOnlineSourceEnabled(
                item,
                libraryTypeOptions,
                type => type.MetadataFetchers.Contains(provider.Name, StringComparer.OrdinalIgnoreCase),
                _baseItemManager.IsMetadataFetcherEnabled(item, libraryTypeOptions, provider.Name));
        }

        /// <summary>
        /// The name of an artist or a person is sent to a source only if a library that holds their media uses it.
        /// </summary>
        private bool IsOnlineSourceEnabled(BaseItem item, TypeOptions? libraryTypeOptions, Func<TypeOptions, bool> usesSource, bool isEnabled)
            => libraryTypeOptions is null && (item is MusicArtist or Person)
                ? _itemOptions.AnyLibraryOfItsMedia(item, usesSource, isEnabled)
                : isEnabled;

        private static int GetConfiguredOrder(string[] order, string providerName)
        {
            var index = Array.IndexOf(order, providerName);

            if (index != -1)
            {
                return index;
            }

            // default to end
            return int.MaxValue;
        }

        private static int GetDefaultOrder(object provider)
        {
            if (provider is IHasOrder hasOrder)
            {
                return hasOrder.Order;
            }

            // after items that want to be first (~0) but before items that want to be last (~100)
            return 50;
        }

        /// <inheritdoc/>
        public MetadataPluginSummary[] GetAllMetadataPlugins()
        {
            return new[]
            {
                GetPluginSummary<Movie>(),
                GetPluginSummary<BoxSet>(),
                GetPluginSummary<Book>(),
                GetPluginSummary<Series>(),
                GetPluginSummary<Season>(),
                GetPluginSummary<Episode>(),
                GetPluginSummary<MusicAlbum>(),
                GetPluginSummary<MusicArtist>(),
                GetPluginSummary<Audio>(),
                GetPluginSummary<AudioBook>(),
                GetPluginSummary<Studio>(),
                GetPluginSummary<MusicVideo>(),
                GetPluginSummary<Video>()
            };
        }

        private MetadataPluginSummary GetPluginSummary<T>()
            where T : BaseItem, new()
        {
            // Give it a dummy path just so that it looks like a file system item
            var dummy = new T
            {
                Path = Path.Combine(_appPaths.InternalMetadataPath, "dummy"),
                ParentId = Guid.NewGuid()
            };

            var options = GetMetadataOptions(dummy);

            var summary = new MetadataPluginSummary
            {
                ItemType = typeof(T).Name
            };

            var libraryOptions = new LibraryOptions();

            var imageProviders = GetImageProvidersInternal(
                dummy,
                libraryOptions,
                options,
                new ImageRefreshOptions(new DirectoryService(_fileSystem)),
                true).ToList();

            var pluginList = summary.Plugins.ToList();

            AddMetadataPlugins(pluginList, dummy, libraryOptions, options);
            AddImagePlugins(pluginList, imageProviders);

            // Subtitle fetchers
            var subtitleProviders = _subtitleManager.GetSupportedProviders(dummy);
            pluginList.AddRange(subtitleProviders.Select(i => new MetadataPlugin
            {
                Name = i.Name,
                Type = MetadataPluginType.SubtitleFetcher
            }));

            // Lyric fetchers
            var lyricProviders = _lyricManager.GetSupportedProviders(dummy);
            pluginList.AddRange(lyricProviders.Select(i => new MetadataPlugin
            {
                Name = i.Name,
                Type = MetadataPluginType.LyricFetcher
            }));

            // Media segment providers
            var mediaSegmentProviders = _mediaSegmentManager.GetSupportedProviders(dummy);
            pluginList.AddRange(mediaSegmentProviders.Select(i => new MetadataPlugin
            {
                Name = i.Name,
                Type = MetadataPluginType.MediaSegmentProvider
            }));

            // Similar items providers
            var similarItemsProviders = _similarItemsManager.GetSimilarItemsProviders<T>();
            pluginList.AddRange(similarItemsProviders.Select(i => new MetadataPlugin
            {
                Name = i.Name,
                Type = i.Type
            }));

            summary.Plugins = pluginList.ToArray();

            var supportedImageTypes = imageProviders.OfType<IRemoteImageProvider>()
                .SelectMany(i => i.GetSupportedImages(dummy))
                .ToList();

            supportedImageTypes.AddRange(imageProviders.OfType<IDynamicImageProvider>()
                .SelectMany(i => i.GetSupportedImages(dummy)));

            summary.SupportedImageTypes = supportedImageTypes.Distinct().ToArray();

            return summary;
        }

        private void AddMetadataPlugins<T>(List<MetadataPlugin> list, T item, LibraryOptions libraryOptions, MetadataOptions options)
            where T : BaseItem
        {
            var libraryPath = GetLibraryPathForItem(item);
            var providers = GetMetadataProvidersInternal<T>(item, libraryOptions, options, true, true, libraryPath).ToList();

            // Locals
            list.AddRange(providers.Where(i => i is ILocalMetadataProvider).Select(i => new MetadataPlugin
            {
                Name = i.Name,
                Type = MetadataPluginType.LocalMetadataProvider
            }));

            // Fetchers
            list.AddRange(providers.OfType<IRemoteMetadataProvider>().Select(i => new MetadataPlugin
            {
                Name = i.Name,
                Type = MetadataPluginType.MetadataFetcher,
                RequiresLibraryOptIn = i is ILibraryOptInMetadataProvider
            }));

            // Savers
            list.AddRange(_metadataExporter.GetSavers(item, libraryOptions, ItemUpdateType.MetadataEdit, true).OrderBy(i => i.Name).Select(i => new MetadataPlugin
            {
                Name = i.Name,
                Type = MetadataPluginType.MetadataSaver
            }));
        }

        private void AddImagePlugins(List<MetadataPlugin> list, List<IImageProvider> imageProviders)
        {
            // Locals
            list.AddRange(imageProviders.Where(i => i is ILocalImageProvider).Select(i => new MetadataPlugin
            {
                Name = i.Name,
                Type = MetadataPluginType.LocalImageProvider
            }));

            // Fetchers
            list.AddRange(imageProviders.Where(i => i is IDynamicImageProvider || (i is IRemoteImageProvider)).Select(i => new MetadataPlugin
            {
                Name = i.Name,
                Type = MetadataPluginType.ImageFetcher
            }));
        }

        /// <inheritdoc/>
        public MetadataOptions GetMetadataOptions(BaseItem item)
            => _configurationManager.GetMetadataOptionsForType(item.GetType().Name) ?? new MetadataOptions();

        /// <inheritdoc/>
        public async Task<IEnumerable<RemoteSearchResult>> GetRemoteSearchResults<TItemType, TLookupType>(RemoteSearchQuery<TLookupType> searchInfo, CancellationToken cancellationToken)
            where TItemType : BaseItem, new()
            where TLookupType : ItemLookupInfo
            => (await SearchAsync<TItemType, TLookupType>(searchInfo, cancellationToken).ConfigureAwait(false)).Results;

        /// <inheritdoc/>
        public Task<RemoteSearchResponse> SearchAsync<TItemType, TLookupType>(RemoteSearchQuery<TLookupType> searchInfo, CancellationToken cancellationToken)
            where TItemType : BaseItem, new()
            where TLookupType : ItemLookupInfo
        {
            BaseItem? referenceItem = null;

            if (!searchInfo.ItemId.IsEmpty())
            {
                referenceItem = _itemLookup.GetItemById(searchInfo.ItemId);
            }

            return SearchAsync<TItemType, TLookupType>(searchInfo, referenceItem, cancellationToken);
        }

        private async Task<RemoteSearchResponse> SearchAsync<TItemType, TLookupType>(RemoteSearchQuery<TLookupType> searchInfo, BaseItem? referenceItem, CancellationToken cancellationToken)
            where TItemType : BaseItem, new()
            where TLookupType : ItemLookupInfo
        {
            LibraryOptions libraryOptions;

            if (referenceItem is null)
            {
                // Give it a dummy path just so that it looks like a file system item
                var dummy = new TItemType
                {
                    Path = Path.Combine(_appPaths.InternalMetadataPath, "dummy"),
                    ParentId = Guid.NewGuid()
                };

                dummy.SetParent(new Folder());

                referenceItem = dummy;
                libraryOptions = new LibraryOptions();
            }
            else
            {
                libraryOptions = _itemOptions.GetLibraryOptions(referenceItem);
            }

            var options = GetMetadataOptions(referenceItem);
            var libraryPath = GetLibraryPathForItem(referenceItem);
            var enabled = GetSearchProviders(searchInfo.IncludeDisabledProviders, false);
            var disabled = GetSearchProviders(true, true).Except(enabled).ToArray();

            if (string.IsNullOrWhiteSpace(searchInfo.SearchInfo.MetadataLanguage))
            {
                searchInfo.SearchInfo.MetadataLanguage = _configurationManager.Configuration.PreferredMetadataLanguage;
            }

            if (string.IsNullOrWhiteSpace(searchInfo.SearchInfo.MetadataCountryCode))
            {
                searchInfo.SearchInfo.MetadataCountryCode = _configurationManager.Configuration.MetadataCountryCode;
            }

            var resultList = new List<RemoteSearchResult>();
            var sources = new List<RemoteSearchSource>();

            foreach (var provider in enabled)
            {
                if (provider is IKeyedMetadataProvider { IsConfigured: false })
                {
                    sources.Add(new RemoteSearchSource(provider.Name, RemoteSearchSourceState.NotConfigured));
                    continue;
                }

                try
                {
                    var results = await provider.GetSearchResults(searchInfo.SearchInfo, cancellationToken).ConfigureAwait(false);

                    foreach (var result in results)
                    {
                        result.SearchProviderName = provider.Name;

                        var existingMatch = resultList.FirstOrDefault(i => i.ProviderIds.Any(p => string.Equals(result.GetProviderId(p.Key), p.Value, StringComparison.OrdinalIgnoreCase)));

                        if (existingMatch is null)
                        {
                            resultList.Add(result);
                        }
                        else
                        {
                            foreach (var providerId in result.ProviderIds)
                            {
                                existingMatch.ProviderIds.TryAdd(providerId.Key, providerId.Value);
                            }

                            if (string.IsNullOrWhiteSpace(existingMatch.ImageUrl))
                            {
                                existingMatch.ImageUrl = result.ImageUrl;
                            }
                        }
                    }

                    sources.Add(new RemoteSearchSource(provider.Name, RemoteSearchSourceState.Answered));
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
#pragma warning disable CA1031 // do not catch general exception types
                catch (Exception ex)
#pragma warning restore CA1031 // do not catch general exception types
                {
                    _logger.LogError(ex, "Provider {ProviderName} failed to retrieve search results", provider.Name);
                    sources.Add(new RemoteSearchSource(provider.Name, GetFailureState(ex)));
                }
            }

            sources.AddRange(disabled.Select(i => new RemoteSearchSource(i.Name, RemoteSearchSourceState.Disabled)));
            return new RemoteSearchResponse(resultList, sources);

            IRemoteSearchProvider<TLookupType>[] GetSearchProviders(bool includeDisabled, bool includeOptIn)
                => GetMetadataProvidersInternal<TItemType>(referenceItem, libraryOptions, options, includeDisabled, includeOptIn, libraryPath)
                    .OfType<IRemoteSearchProvider<TLookupType>>()
                    .Where(i => string.IsNullOrEmpty(searchInfo.SearchProviderName)
                        || string.Equals(i.Name, searchInfo.SearchProviderName, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
        }

        private static RemoteSearchSourceState GetFailureState(Exception exception)
            => exception switch
            {
                // TMDbLib reports a refused key with this type.
                UnauthorizedAccessException => RemoteSearchSourceState.KeyRejected,
                RequestLimitExceededException => RemoteSearchSourceState.RateLimited,
                HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } => RemoteSearchSourceState.KeyRejected,
                HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => RemoteSearchSourceState.RateLimited,
                _ => RemoteSearchSourceState.Failed
            };

        private IEnumerable<IExternalId> GetExternalIds(IHasProviderIds item)
        {
            return _externalIds.Where(i =>
            {
                try
                {
                    return i.Supports(item);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in {Type}.Supports", i.GetType().Name);
                    return false;
                }
            });
        }

        /// <inheritdoc/>
        public IEnumerable<ExternalUrl> GetExternalUrls(BaseItem item)
        {
            return _externalUrlProviders
                .SelectMany(p => p
                    .GetExternalUrls(item)
                    .Select(externalUrl => new ExternalUrl { Name = p.Name, Url = externalUrl }));
        }

        /// <inheritdoc/>
        public IEnumerable<ExternalIdInfo> GetExternalIdInfos(IHasProviderIds item)
        {
            return GetExternalIds(item)
                .Select(i => new ExternalIdInfo(
                    name: i.ProviderName,
                    key: i.Key,
                    type: i.Type));
        }

        /// <inheritdoc/>
        public HashSet<Guid> GetRefreshQueue()
        {
            lock (_refreshQueueLock)
            {
                return _refreshQueue.UnorderedItems.Select(x => x.Element.ItemId).ToHashSet();
            }
        }

        /// <inheritdoc/>
        public void QueueRefresh(Guid itemId, MetadataRefreshOptions options, RefreshPriority priority)
        {
            if (itemId.IsEmpty())
            {
                throw new ArgumentException("Guid can't be empty", nameof(itemId));
            }

            if (_disposed)
            {
                return;
            }

            lock (_refreshQueueLock)
            {
                _refreshQueue.Enqueue((itemId, options), priority);

                if (!_isProcessingRefreshQueue)
                {
                    _isProcessingRefreshQueue = true;
                    Task.Run(StartProcessingRefreshQueue);
                }
            }
        }

        private async Task StartProcessingRefreshQueue()
        {
            if (_disposed)
            {
                return;
            }

            var cancellationToken = _disposeCancellationTokenSource.Token;

            _scans.ClearIgnoreRuleCache();
            while (TryTakeRefresh(out var refreshItem))
            {
                if (_disposed)
                {
                    return;
                }

                try
                {
                    var item = _itemLookup.GetItemById(refreshItem.ItemId);
                    if (item is null)
                    {
                        continue;
                    }

                    var task = item is MusicArtist artist
                        ? RefreshArtist(artist, refreshItem.RefreshOptions, cancellationToken)
                        : RefreshItem(item, refreshItem.RefreshOptions, cancellationToken);

                    await task.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error refreshing item");
                }
            }

            _scans.ClearIgnoreRuleCache();
        }

        /// <summary>Takes the next item, or ends the processing in the same step so that no item is left behind.</summary>
        private bool TryTakeRefresh(out (Guid ItemId, MetadataRefreshOptions RefreshOptions) refreshItem)
        {
            lock (_refreshQueueLock)
            {
                if (_refreshQueue.TryDequeue(out refreshItem, out _))
                {
                    return true;
                }

                _isProcessingRefreshQueue = false;
                return false;
            }
        }

        private async Task RefreshItem(BaseItem item, MetadataRefreshOptions options, CancellationToken cancellationToken)
        {
            await this.RefreshItemAsync(item, options, cancellationToken).ConfigureAwait(false);

            // Collection folders don't validate their children so we'll have to simulate that here
            switch (item)
            {
                case CollectionFolder collectionFolder:
                    await RefreshCollectionFolderChildren(options, collectionFolder, cancellationToken).ConfigureAwait(false);
                    break;
                case Folder folder:
                    await folder.ValidateChildren(_validation, new Progress<double>(), options, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;
            }
        }

        private async Task RefreshCollectionFolderChildren(MetadataRefreshOptions options, CollectionFolder collectionFolder, CancellationToken cancellationToken)
        {
            foreach (var child in collectionFolder.GetPhysicalFolders(_itemLookup))
            {
                await this.RefreshItemAsync(child, options, cancellationToken).ConfigureAwait(false);

                await child.ValidateChildren(_validation, new Progress<double>(), options, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task RefreshArtist(MusicArtist item, MetadataRefreshOptions options, CancellationToken cancellationToken)
        {
            var albums = _itemRepository
                .GetItemList(new InternalItemsQuery
                {
                    IncludeItemTypes = new[] { BaseItemKind.MusicAlbum },
                    ArtistIds = new[] { item.Id },
                    DtoOptions = new DtoOptions(false)
                    {
                        EnableImages = false
                    }
                })
                .OfType<MusicAlbum>();

            var musicArtists = albums
                .Select(i => i.MusicArtist)
                .Where(i => i is not null)
                .Distinct();

            var musicArtistRefreshTasks = musicArtists.Select(i => i.ValidateChildren(_validation, new Progress<double>(), options, true, false, cancellationToken));

            await Task.WhenAll(musicArtistRefreshTasks).ConfigureAwait(false);

            try
            {
                await this.RefreshItemAsync(item, options, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error refreshing library");
            }
        }

        /// <inheritdoc/>
        public Task RefreshFullItem(BaseItem item, MetadataRefreshOptions options, CancellationToken cancellationToken)
        {
            return RefreshItem(item, options, cancellationToken);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Releases unmanaged and optionally managed resources.
        /// </summary>
        /// <param name="disposing"><c>true</c> to release both managed and unmanaged resources; <c>false</c> to release only unmanaged resources.</param>
        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
            {
                return;
            }

            if (disposing)
            {
                _libraryOptions.Updated -= OnLibraryOptionsUpdated;

                if (!_disposeCancellationTokenSource.IsCancellationRequested)
                {
                    _disposeCancellationTokenSource.Cancel();
                }

                _disposeCancellationTokenSource.Dispose();
            }

            _disposed = true;
        }

        private void OnLibraryOptionsUpdated(object? sender, LibraryOptionsUpdatedEventArgs e)
        {
            var keysToRemove = _metadataProviderCache.Keys
                .Where(k => string.Equals(k.LibraryPath, e.LibraryPath, StringComparison.Ordinal))
                .ToList();

            foreach (var key in keysToRemove)
            {
                _metadataProviderCache.TryRemove(key, out _);
            }

            _logger.LogDebug("Invalidated metadata provider cache for library: {LibraryPath}", e.LibraryPath.ToSingleLogLine());
        }

        internal void ClearMetadataProviderCache()
        {
            _metadataProviderCache.Clear();
            _logger.LogDebug("Cleared entire metadata provider cache");
        }

        /// <summary>
        /// Cache key for metadata provider lookups.
        /// </summary>
        /// <param name="LibraryPath">The library path for the collection folder.</param>
        /// <param name="ItemTypeName">The item type name.</param>
        /// <param name="IncludeDisabled">Whether to include disabled providers.</param>
        /// <param name="ForceEnableInternetMetadata">Whether internet metadata is force-enabled.</param>
        private readonly record struct MetadataProviderCacheKey(
            string LibraryPath,
            string ItemTypeName,
            bool IncludeDisabled,
            bool ForceEnableInternetMetadata);
    }
}
