using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller;
using Tesserafin.Controller.BaseItemManager;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Persistence;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.IO;
using Tesserafin.Model.Providers;
using Tesserafin.Providers.Manager;
using TMDbLib.Objects.Exceptions;
using Xunit;

// Allow Moq to see internal class
[assembly: InternalsVisibleTo("DynamicProxyGenAssembly2")]

namespace Tesserafin.Providers.Tests.Manager
{
    public class ProviderManagerTests
    {
        private static readonly ILogger<ProviderManager> _logger = new NullLogger<ProviderManager>();

        public static TheoryData<Mock<IMetadataService>[], int> RefreshSingleItemOrderData()
            => new()
            {
                // no order set, uses provided order
                {
                    new[]
                    {
                        MockIMetadataService(true, true),
                        MockIMetadataService(true, true)
                    },
                    0
                },
                // sort order sets priority when all match
                {
                    new[]
                    {
                        MockIMetadataService(true, true, 1),
                        MockIMetadataService(true, true, 0),
                        MockIMetadataService(true, true, 2)
                    },
                    1
                },
                // CanRefreshPrimary prioritized
                {
                    new[]
                    {
                        MockIMetadataService(false, true),
                        MockIMetadataService(true, true),
                    },
                    1
                },
                // falls back to CanRefresh
                {
                    new[]
                    {
                        MockIMetadataService(false, false),
                        MockIMetadataService(false, true)
                    },
                    1
                },
            };

        [Theory]
        [MemberData(nameof(RefreshSingleItemOrderData))]
        public async Task RefreshSingleItem_ServiceOrdering_FollowsPriority(Mock<IMetadataService>[] servicesList, int expectedIndex)
        {
            var item = new Movie();

            using var providerManager = GetProviderManager();
            AddParts(providerManager, metadataServices: servicesList.Select(s => s.Object).ToArray());

            var refreshOptions = new MetadataRefreshOptions(Mock.Of<IDirectoryService>(MockBehavior.Strict));
            var actual = await providerManager.RefreshSingleItem(item, refreshOptions, CancellationToken.None);

            Assert.Equal(ItemUpdateType.MetadataDownload, actual);
            for (var i = 0; i < servicesList.Length; i++)
            {
                var times = i == expectedIndex ? Times.Once() : Times.Never();
                servicesList[i].Verify(mock => mock.RefreshMetadata(It.IsAny<BaseItem>(), It.IsAny<MetadataRefreshOptions>(), It.IsAny<CancellationToken>()), times);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task RefreshSingleItem_RefreshMetadata_WhenServiceFound(bool serviceFound)
        {
            var item = new Movie();

            var servicesList = new[] { MockIMetadataService(false, serviceFound) };

            using var providerManager = GetProviderManager();
            AddParts(providerManager, metadataServices: servicesList.Select(s => s.Object).ToArray());

            var refreshOptions = new MetadataRefreshOptions(Mock.Of<IDirectoryService>(MockBehavior.Strict));
            var actual = await providerManager.RefreshSingleItem(item, refreshOptions, CancellationToken.None);

            var expectedResult = serviceFound ? ItemUpdateType.MetadataDownload : ItemUpdateType.None;
            Assert.Equal(expectedResult, actual);
        }

        public static TheoryData<int?[], int[]> GetImageProvidersOrderData()
            => new()
            {
                { [null, null, null], [0, 1, 2] }, // no order, uses provided order
                { [null, 1, null], [1, 0, 2] }, // one item with defined order
                { [2, 1, 0], [2, 1, 0] }, // full reverse order
            };

        [Theory]
        [MemberData(nameof(GetImageProvidersOrderData))]
        public void GetImageProviders_ProviderOrder_MatchesExpected(int?[] orders, int[] expectedOrder)
        {
            var item = new Movie();
            var providerList = orders.Select((order, i) => (IImageProvider)MockIImageProvider<ILocalImageProvider>("Provider" + i, item, order: order)).ToList();

            using var providerManager = GetProviderManager();
            AddParts(providerManager, imageProviders: providerList);

            var refreshOptions = new ImageRefreshOptions(Mock.Of<IDirectoryService>(MockBehavior.Strict));
            var actualProviders = providerManager.GetImageProviders(item, refreshOptions).ToList();

            Assert.Equal(expectedOrder, actualProviders.Select(i => providerList.IndexOf(i)));
        }

        [Theory]
        [InlineData(nameof(ILocalImageProvider), true)]
        [InlineData(nameof(IDynamicImageProvider), true)]
        [InlineData(nameof(IRemoteImageProvider), false)]
        public void GetImageProviders_WithoutOnlineSources_KeepsWhatReadsTheMedia(string providerType, bool expected)
        {
            GetImageProviders_CanRefreshImages_Tester(providerType, true, expected, goesOnline: false);
        }

        [Theory]
        [InlineData(true, false, true)]
        [InlineData(false, false, false)]
        [InlineData(true, true, false)]
        public void GetImageProviders_CanRefreshImagesBasic_WhenSupportsWithoutError(bool supports, bool errorOnSupported, bool expected)
        {
            GetImageProviders_CanRefreshImages_Tester(nameof(IImageProvider), supports, expected, errorOnSupported: errorOnSupported);
        }

        [Theory]
        [InlineData(nameof(ILocalImageProvider), false, true)]
        [InlineData(nameof(ILocalImageProvider), true, true)]
        [InlineData(nameof(IImageProvider), false, false)]
        [InlineData(nameof(IImageProvider), true, true)]
        public void GetImageProviders_CanRefreshImagesLocked_WhenLocalOrFullRefresh(string providerType, bool fullRefresh, bool expected)
        {
            GetImageProviders_CanRefreshImages_Tester(providerType, true, expected, itemLocked: true, fullRefresh: fullRefresh);
        }

        [Theory]
        [InlineData(nameof(ILocalImageProvider), false, true)]
        [InlineData(nameof(IRemoteImageProvider), true, true)]
        [InlineData(nameof(IDynamicImageProvider), true, true)]
        [InlineData(nameof(IRemoteImageProvider), false, false)]
        [InlineData(nameof(IDynamicImageProvider), false, false)]
        public void GetImageProviders_CanRefreshImagesBaseItemEnabled_WhenLocalOrEnabled(string providerType, bool enabled, bool expected)
        {
            GetImageProviders_CanRefreshImages_Tester(providerType, true, expected, baseItemEnabled: enabled);
        }

        private static void GetImageProviders_CanRefreshImages_Tester(
            string providerType,
            bool supports,
            bool expected,
            bool errorOnSupported = false,
            bool itemLocked = false,
            bool fullRefresh = false,
            bool baseItemEnabled = true,
            bool goesOnline = true)
        {
            var item = new Movie
            {
                IsLocked = itemLocked
            };

            var providerName = "provider";
            IImageProvider provider = providerType switch
            {
                "IImageProvider" => MockIImageProvider<IImageProvider>(providerName, item, supports: supports, errorOnSupported: errorOnSupported),
                "ILocalImageProvider" => MockIImageProvider<ILocalImageProvider>(providerName, item, supports: supports, errorOnSupported: errorOnSupported),
                "IRemoteImageProvider" => MockIImageProvider<IRemoteImageProvider>(providerName, item, supports: supports, errorOnSupported: errorOnSupported),
                "IDynamicImageProvider" => MockIImageProvider<IDynamicImageProvider>(providerName, item, supports: supports, errorOnSupported: errorOnSupported),
                _ => throw new ArgumentException("Unexpected provider type")
            };

            var refreshOptions = new ImageRefreshOptions(Mock.Of<IDirectoryService>(MockBehavior.Strict))
            {
                ImageRefreshMode = fullRefresh ? MetadataRefreshMode.FullRefresh : MetadataRefreshMode.Default
            };

            var baseItemManager = new Mock<IBaseItemManager>(MockBehavior.Strict);
            baseItemManager.Setup(i => i.UsesFetchers(item)).Returns(baseItemEnabled);

            using var providerManager = GetProviderManager(baseItemManager: baseItemManager.Object, goesOnline: goesOnline);
            AddParts(providerManager, imageProviders: new[] { provider });

            var actualProviders = providerManager.GetImageProviders(item, refreshOptions).ToArray();

            Assert.Equal(expected ? 1 : 0, actualProviders.Length);
        }

        public static TheoryData<string[], int?[], int[]> GetMetadataProvidersOrderData()
        {
            var l = nameof(ILocalMetadataProvider);
            var r = nameof(IRemoteMetadataProvider);
            return new()
            {
                { [l, l, r, r], [null, null, null, null], [0, 1, 2, 3] }, // no order
                { [l, l, r, r], [2, null, 1, null], [2, 0, 1, 3] }, // partially defined
                { [l, l, r, r], [3, 2, 1, 0], [3, 2, 1, 0] }, // full reverse order
            };
        }

        [Theory]
        [MemberData(nameof(GetMetadataProvidersOrderData))]
        public void GetMetadataProviders_ProviderOrder_MatchesExpected(string[] providers, int?[] orders, int[] expectedOrder)
        {
            var item = new MetadataTestItem();
            var providerList = providers
                .Select((provider, i) => MockIMetadataProviderMapper<MetadataTestItem, MetadataTestItemInfo>(provider, "Provider" + i, order: orders[i]))
                .ToList();

            using var providerManager = GetProviderManager();
            AddParts(providerManager, metadataProviders: providerList);

            var actualProviders = providerManager.GetMetadataProviders<MetadataTestItem>(item).ToList();

            Assert.Equal(expectedOrder, actualProviders.Select(i => providerList.IndexOf(i)));
        }

        [Theory]
        [InlineData(nameof(IMetadataProvider))]
        [InlineData(nameof(ILocalMetadataProvider))]
        [InlineData(nameof(IRemoteMetadataProvider))]
        [InlineData(nameof(ICustomMetadataProvider))]
        public void GetMetadataProviders_CanRefreshMetadataBasic_ReturnsTrue(string providerType)
        {
            GetMetadataProviders_CanRefreshMetadata_Tester(providerType, true);
        }

        [Theory]
        [InlineData(nameof(ILocalMetadataProvider), false, true)]
        [InlineData(nameof(IRemoteMetadataProvider), false, false)]
        [InlineData(nameof(ICustomMetadataProvider), false, false)]
        [InlineData(nameof(ILocalMetadataProvider), true, true)]
        [InlineData(nameof(ICustomMetadataProvider), true, false)]
        public void GetMetadataProviders_CanRefreshMetadataLocked_WhenLocalOrForced(string providerType, bool forced, bool expected)
        {
            GetMetadataProviders_CanRefreshMetadata_Tester(providerType, expected, itemLocked: true, providerForced: forced);
        }

        [Theory]
        [InlineData(nameof(ILocalMetadataProvider), false, true)]
        [InlineData(nameof(ICustomMetadataProvider), false, true)]
        [InlineData(nameof(IRemoteMetadataProvider), false, false)]
        [InlineData(nameof(IRemoteMetadataProvider), true, true)]
        public void GetMetadataProviders_CanRefreshMetadataBaseItemEnabled_WhenEnabledOrNotRemote(string providerType, bool baseItemEnabled, bool expected)
        {
            GetMetadataProviders_CanRefreshMetadata_Tester(providerType, expected, baseItemEnabled: baseItemEnabled);
        }

        [Theory]
        [InlineData(nameof(ILocalMetadataProvider), true)]
        [InlineData(nameof(ICustomMetadataProvider), true)]
        [InlineData(nameof(IRemoteMetadataProvider), false)]
        public void GetMetadataProviders_WithoutOnlineSources_KeepsWhatReadsTheMedia(string providerType, bool expected)
        {
            GetMetadataProviders_CanRefreshMetadata_Tester(providerType, expected, goesOnline: false);
        }

        [Theory]
        [InlineData(nameof(IRemoteMetadataProvider), false, true)]
        [InlineData(nameof(ICustomMetadataProvider), false, true)]
        [InlineData(nameof(ILocalMetadataProvider), false, false)]
        [InlineData(nameof(ILocalMetadataProvider), true, true)]
        public void GetMetadataProviders_CanRefreshMetadataSupportsLocal_WhenSupportsOrNotLocal(string providerType, bool supportsLocalMetadata, bool expected)
        {
            GetMetadataProviders_CanRefreshMetadata_Tester(providerType, expected, supportsLocalMetadata: supportsLocalMetadata);
        }

        [Theory]
        [InlineData(nameof(ICustomMetadataProvider), true)]
        [InlineData(nameof(IRemoteMetadataProvider), true)]
        [InlineData(nameof(ILocalMetadataProvider), true)]
        public void GetMetadataProviders_CanRefreshMetadataOwned(string providerType, bool expected)
        {
            GetMetadataProviders_CanRefreshMetadata_Tester(providerType, expected, ownedItem: true);
        }

        private static void GetMetadataProviders_CanRefreshMetadata_Tester(
            string providerType,
            bool expected,
            bool itemLocked = false,
            bool baseItemEnabled = true,
            bool providerForced = false,
            bool supportsLocalMetadata = true,
            bool ownedItem = false,
            bool goesOnline = true)
        {
            var item = new MetadataTestItem
            {
                IsLocked = itemLocked,
                OwnerId = ownedItem ? Guid.NewGuid() : Guid.Empty,
                EnableLocalMetadata = supportsLocalMetadata
            };

            var providerName = "provider";
            var provider = MockIMetadataProviderMapper<MetadataTestItem, MetadataTestItemInfo>(providerType, providerName, forced: providerForced);

            var baseItemManager = new Mock<IBaseItemManager>(MockBehavior.Strict);
            baseItemManager.Setup(i => i.UsesFetchers(item)).Returns(baseItemEnabled);

            using var providerManager = GetProviderManager(baseItemManager: baseItemManager.Object, goesOnline: goesOnline);
            AddParts(providerManager, metadataProviders: new[] { provider });

            var actualProviders = providerManager.GetMetadataProviders<MetadataTestItem>(item).ToArray();

            Assert.Equal(expected ? 1 : 0, actualProviders.Length);
        }

        [Fact]
        public async Task GetRefreshQueue_CanBeRead_WhileItemsAreQueuedAndTaken()
        {
            using var manager = GetProviderManager(itemLookup: Mock.Of<IItemLookupService>());
            var options = new MetadataRefreshOptions(Mock.Of<IDirectoryService>());

            var writers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
            {
                for (var i = 0; i < 250; i++)
                {
                    manager.QueueRefresh(Guid.NewGuid(), options, RefreshPriority.Normal);
                }
            })).ToArray();
            var written = Task.WhenAll(writers);
            while (!written.IsCompleted)
            {
                manager.GetRefreshQueue();
            }

            await written;
            Assert.True(SpinWait.SpinUntil(() => manager.GetRefreshQueue().Count == 0, TimeSpan.FromSeconds(30)));
        }

        [Fact]
        public async Task QueueRefresh_GoesOnWithTheNextItem_WhenARequestTimesOut()
        {
            var next = Guid.NewGuid();
            var reached = new TaskCompletionSource();
            var lookup = new Mock<IItemLookupService>();
            lookup.Setup(l => l.GetItemById(next)).Callback(reached.SetResult).Returns((BaseItem?)null);
            var ready = new TaskCompletionSource();
            var first = Guid.NewGuid();
            lookup.Setup(l => l.GetItemById(first)).Callback(() => ready.Task.Wait(TimeSpan.FromSeconds(10))).Throws(new TaskCanceledException());
            using var manager = GetProviderManager(itemLookup: lookup.Object);
            var options = new MetadataRefreshOptions(Mock.Of<IDirectoryService>());

            manager.QueueRefresh(first, options, RefreshPriority.High);
            manager.QueueRefresh(next, options, RefreshPriority.Low);
            ready.SetResult();

            await reached.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }

        public static TheoryData<Exception, RemoteSearchSourceState> SearchFailures()
        {
            // TMDbLib keeps the constructor of its rate-limit exception to itself.
            var limited = Activator.CreateInstance(
                typeof(RequestLimitExceededException),
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                [null, null, null],
                null);
            return new()
            {
                { new UnauthorizedAccessException(), RemoteSearchSourceState.KeyRejected },
                { (Exception)limited!, RemoteSearchSourceState.RateLimited },
                { new HttpRequestException(null, null, HttpStatusCode.Unauthorized), RemoteSearchSourceState.KeyRejected },
                { new HttpRequestException(null, null, HttpStatusCode.TooManyRequests), RemoteSearchSourceState.RateLimited },
                { new HttpRequestException("unreachable"), RemoteSearchSourceState.Failed }
            };
        }

        [Theory]
        [MemberData(nameof(SearchFailures))]
        public async Task SearchAsync_KeepsTheMatches_WhenAnotherProviderFails(Exception failure, RemoteSearchSourceState state)
        {
            var broken = SearchProvider("Broken");
            broken.Setup(p => p.GetSearchResults(It.IsAny<MovieInfo>(), It.IsAny<CancellationToken>())).ThrowsAsync(failure);
            var working = SearchProvider("Working");
            working.Setup(p => p.GetSearchResults(It.IsAny<MovieInfo>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync([new RemoteSearchResult { Name = "Match" }]);

            var response = await SearchMovies([broken.Object, working.Object]);

            Assert.Equal("Match", Assert.Single(response.Results).Name);
            Assert.Equal([new("Broken", state), new("Working", RemoteSearchSourceState.Answered)], response.Sources);
        }

        // The mocks are strict: a search on a provider that must not be asked throws.
        [Fact]
        public async Task SearchAsync_DoesNotAsk_AProviderWithoutKey()
        {
            var keyless = SearchProvider("Keyless");
            keyless.As<IKeyedMetadataProvider>().SetupGet(p => p.IsConfigured).Returns(false);

            var response = await SearchMovies([keyless.Object]);

            Assert.Empty(response.Results);
            Assert.Equal([new("Keyless", RemoteSearchSourceState.NotConfigured)], response.Sources);
        }

        [Fact]
        public async Task SearchAsync_AsksNobody_ForALibraryThatStaysOffline()
        {
            var response = await SearchMovies([SearchProvider("Any").Object], goesOnline: false);

            Assert.Empty(response.Results);
            Assert.Equal([new("Any", RemoteSearchSourceState.Disabled)], response.Sources);
        }

        private static Mock<IRemoteMetadataProvider<Movie, MovieInfo>> SearchProvider(string name)
        {
            var provider = new Mock<IRemoteMetadataProvider<Movie, MovieInfo>>(MockBehavior.Strict);
            provider.SetupGet(p => p.Name).Returns(name);
            return provider;
        }

        private static async Task<RemoteSearchResponse> SearchMovies(IMetadataProvider[] providers, bool goesOnline = true)
        {
            var root = new AggregateFolder { Id = Guid.NewGuid() };
            var movie = new Movie { Id = Guid.NewGuid(), ParentId = root.Id, Path = "/media/film.mkv" };
            var lookup = new Mock<IItemLookupService>(MockBehavior.Strict);
            lookup.Setup(l => l.GetItemById(root.Id)).Returns(root);
            lookup.Setup(l => l.GetItemById(movie.Id)).Returns(movie);
            using var manager = GetProviderManager(itemLookup: lookup.Object, goesOnline: goesOnline);
            AddParts(manager, metadataProviders: providers);
            return await ((IRemoteSearchManager)manager).SearchAsync<Movie, MovieInfo>(
                new RemoteSearchQuery<MovieInfo> { ItemId = movie.Id, SearchInfo = new MovieInfo() },
                TestContext.Current.CancellationToken);
        }

        [Fact]
        public async Task RefreshItem_OwnedItemsChanged_ForcesTheOwnerSave()
        {
            var (manager, _, received) = WithCapturingService();
            using var disposable = manager;
            var owner = new OwnerItem { Path = "/media/owner.mkv", OwnedResult = () => Task.FromResult(true) };
            var options = new MetadataRefreshOptions(Mock.Of<IDirectoryService>());

            await manager.RefreshItemAsync(owner, options, CancellationToken.None);

            Assert.Equal(1, owner.OwnedCalls);
            Assert.True(Assert.Single(received).ForceSave);
            Assert.False(options.ForceSave);
        }

        [Fact]
        public async Task RefreshItem_OwnedItemsFailure_IsLogged_AndTheOwnerStillRefreshes()
        {
            var (manager, _, received) = WithCapturingService();
            using var disposable = manager;
            var owner = new OwnerItem { Path = "/media/owner.mkv", OwnedResult = () => throw new InvalidOperationException("owned failed") };

            await manager.RefreshItemAsync(owner, new MetadataRefreshOptions(Mock.Of<IDirectoryService>()), CancellationToken.None);

            Assert.False(Assert.Single(received).ForceSave);
        }

        [Fact]
        public async Task RefreshItem_OwnedItemsCancellation_Propagates_WithoutRefreshingTheOwner()
        {
            var (manager, _, received) = WithCapturingService();
            using var disposable = manager;
            using var cancellation = new CancellationTokenSource();
            await cancellation.CancelAsync();
            var owner = new OwnerItem { Path = "/media/owner.mkv", OwnedResult = () => Task.FromCanceled<bool>(cancellation.Token) };

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manager.RefreshItemAsync(owner, new MetadataRefreshOptions(Mock.Of<IDirectoryService>()), cancellation.Token));

            Assert.Empty(received);
        }

        [Theory]
        [InlineData(false, "/media/owner.mkv")]
        [InlineData(true, "https://example.test/owner.mkv")]
        public async Task RefreshItem_SkipsTheOwnedStep_ForItemsWithoutLocalOwnedItems(bool supportsOwnedItems, string path)
        {
            var (manager, _, received) = WithCapturingService();
            using var disposable = manager;
            var owner = new OwnerItem { Path = path, Supports = supportsOwnedItems, OwnedResult = () => Task.FromResult(true) };

            await manager.RefreshItemAsync(owner, new MetadataRefreshOptions(Mock.Of<IDirectoryService>()), CancellationToken.None);

            Assert.Equal(0, owner.OwnedCalls);
            Assert.Single(received);
        }

        [Fact]
        public void Entities_NoLongerRefreshThemselves()
        {
            Assert.Null(typeof(BaseItem).GetMethod("RefreshMetadata"));
            Assert.Null(typeof(IItemMetadataDispatcher).GetMethod("ReportOwnedItemRefreshFailure"));
        }

        private static (ProviderManager Manager, Mock<IMetadataService> Service, List<MetadataRefreshOptions> Received) WithCapturingService()
        {
            var received = new List<MetadataRefreshOptions>();
            var service = MockIMetadataService(false, true);
            service.Setup(s => s.RefreshMetadata(It.IsAny<BaseItem>(), It.IsAny<MetadataRefreshOptions>(), It.IsAny<CancellationToken>()))
                .Callback((BaseItem _, MetadataRefreshOptions options, CancellationToken _) => received.Add(options))
                .Returns(Task.FromResult(ItemUpdateType.None));
            var manager = GetProviderManager();
            AddParts(manager, metadataServices: [service.Object]);
            return (manager, service, received);
        }

        private static Mock<IMetadataService> MockIMetadataService(bool refreshPrimary, bool canRefresh, int order = 0)
        {
            var service = new Mock<IMetadataService>(MockBehavior.Strict);
            service.Setup(s => s.Order)
                .Returns(order);
            service.Setup(s => s.CanRefreshPrimary(It.IsAny<Type>()))
                .Returns(refreshPrimary);
            service.Setup(s => s.CanRefresh(It.IsAny<BaseItem>()))
                .Returns(canRefresh);
            service.Setup(s => s.RefreshMetadata(It.IsAny<BaseItem>(), It.IsAny<MetadataRefreshOptions>(), It.IsAny<CancellationToken>()))
                .Returns(Task.FromResult(ItemUpdateType.MetadataDownload));
            return service;
        }

        private static IImageProvider MockIImageProvider<TProviderType>(string name, BaseItem expectedType, bool supports = true, int? order = null, bool errorOnSupported = false)
            where TProviderType : class, IImageProvider
        {
            Mock<IHasOrder>? hasOrder = null;
            if (order is not null)
            {
                hasOrder = new Mock<IHasOrder>(MockBehavior.Strict);
                hasOrder.Setup(i => i.Order)
                    .Returns((int)order);
            }

            var provider = hasOrder is null
                ? new Mock<TProviderType>(MockBehavior.Strict)
                : hasOrder.As<TProviderType>();
            provider.Setup(p => p.Name)
                .Returns(name);
            if (errorOnSupported)
            {
                provider.Setup(p => p.Supports(It.IsAny<BaseItem>()))
                    .Throws(new ArgumentException("Provider threw exception on Supports(item)"));
            }
            else
            {
                provider.Setup(p => p.Supports(expectedType))
                    .Returns(supports);
            }

            return provider.Object;
        }

        private static IMetadataProvider<TItemType> MockIMetadataProviderMapper<TItemType, TLookupInfoType>(string typeName, string providerName, int? order = null, bool forced = false)
            where TItemType : BaseItem, IHasLookupInfo<TLookupInfoType>
            where TLookupInfoType : ItemLookupInfo, new()
            => typeName switch
            {
                "ILocalMetadataProvider" => MockIMetadataProvider<ILocalMetadataProvider<TItemType>, TItemType>(providerName, order, forced),
                "IRemoteMetadataProvider" => MockIMetadataProvider<IRemoteMetadataProvider<TItemType, TLookupInfoType>, TItemType>(providerName, order, forced),
                "ICustomMetadataProvider" => MockIMetadataProvider<ICustomMetadataProvider<TItemType>, TItemType>(providerName, order, forced),
                _ => MockIMetadataProvider<IMetadataProvider<TItemType>, TItemType>(providerName, order, forced)
            };

        private static IMetadataProvider<TItemType> MockIMetadataProvider<TProviderType, TItemType>(string name, int? order = null, bool forced = false)
            where TProviderType : class, IMetadataProvider<TItemType>
            where TItemType : BaseItem
        {
            Mock<IForcedProvider>? forcedProvider = null;
            if (forced)
            {
                forcedProvider = new Mock<IForcedProvider>();
            }

            Mock<IHasOrder>? hasOrder = null;
            if (order is not null)
            {
                hasOrder = forcedProvider is null ? new Mock<IHasOrder>() : forcedProvider.As<IHasOrder>();
                hasOrder.Setup(i => i.Order)
                    .Returns((int)order);
            }

            var provider = hasOrder is null
                ? new Mock<TProviderType>(MockBehavior.Strict)
                : hasOrder.As<TProviderType>();
            provider.Setup(p => p.Name)
                .Returns(name);

            return provider.Object;
        }

        private static ProviderManager GetProviderManager(
            IBaseItemManager? baseItemManager = null,
            IItemLookupService? itemLookup = null,
            bool goesOnline = true)
        {
            var serverConfigurationManager = new Mock<IServerConfigurationManager>(MockBehavior.Strict);
            serverConfigurationManager.Setup(i => i.Configuration).Returns(new ServerConfiguration());

            var itemOptions = new Mock<ILibraryItemOptions>(MockBehavior.Strict);
            itemOptions.Setup(i => i.MayGoOnline(It.IsAny<BaseItem>())).Returns(goesOnline);
            baseItemManager ??= Mock.Of<IBaseItemManager>(manager => manager.UsesFetchers(It.IsAny<BaseItem>()));

            var writes = Mock.Of<IItemWriteCommands>();
            var images = Mock.Of<IItemImageService>();
            var deletions = Mock.Of<IItemDeletionCommands>();
            var repository = Mock.Of<IItemRepository>();
            itemLookup ??= Mock.Of<IItemLookupService>();
            var providerManager = new ProviderManager(
                writes,
                Mock.Of<IItemMetadataExporter>(),
                images,
                deletions,
                Mock.Of<IFolderValidationServices>(),
                serverConfigurationManager.Object,
                Mock.Of<ILibraryMonitor>(),
                _logger,
                Mock.Of<IFileSystem>(),
                Mock.Of<IServerApplicationPaths>(),
                itemOptions.Object,
                repository,
                itemLookup,
                Mock.Of<ILibraryScanCoordinator>(),
                baseItemManager,
                Mock.Of<IRemoteImageSource>(),
                Mock.Of<IItemReadServices>());

            return providerManager;
        }

        private static void AddParts(
            ProviderManager providerManager,
            IEnumerable<IImageProvider>? imageProviders = null,
            IEnumerable<IMetadataService>? metadataServices = null,
            IEnumerable<IMetadataProvider>? metadataProviders = null,
            IEnumerable<IMetadataSaver>? metadataSavers = null,
            IEnumerable<IExternalId>? externalIds = null,
            IEnumerable<IExternalUrlProvider>? externalUrlProviders = null)
        {
            imageProviders ??= Array.Empty<IImageProvider>();
            metadataServices ??= Array.Empty<IMetadataService>();
            metadataProviders ??= Array.Empty<IMetadataProvider>();
            metadataSavers ??= Array.Empty<IMetadataSaver>();
            externalIds ??= Array.Empty<IExternalId>();
            externalUrlProviders ??= Array.Empty<IExternalUrlProvider>();

            providerManager.AddParts(imageProviders, metadataServices, metadataProviders, externalIds, externalUrlProviders);
        }

        /// <summary>An item whose owned-items step is scripted by the test.</summary>
        private sealed class OwnerItem : BaseItem
        {
            public bool Supports { get; init; } = true;

            public Func<Task<bool>> OwnedResult { get; init; } = () => Task.FromResult(false);

            public int OwnedCalls { get; private set; }

            public override bool SupportsOwnedItems => Supports;

            public override Task<bool> RefreshOwnedItemsAsync(IItemDeletionCommands deletions, IItemWriteCommands writes, IItemMetadataDispatcher providers, MetadataRefreshOptions options, CancellationToken cancellationToken)
            {
                OwnedCalls++;
                return OwnedResult();
            }
        }

        /// <summary>
        /// Simple <see cref="BaseItem"/> extension to make SupportsLocalMetadata directly settable.
        /// </summary>
        internal class MetadataTestItem : BaseItem, IHasLookupInfo<MetadataTestItemInfo>
        {
            public bool EnableLocalMetadata { get; set; } = true;

            public override bool SupportsLocalMetadata => EnableLocalMetadata;

            public MetadataTestItemInfo GetLookupInfo()
            {
                return GetItemLookupInfo<MetadataTestItemInfo>();
            }
        }

        internal class MetadataTestItemInfo : ItemLookupInfo
        {
        }
    }
}
