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
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Lyrics;
using Tesserafin.Controller.MediaSegments;
using Tesserafin.Controller.Persistence;
using Tesserafin.Controller.Providers;
using Tesserafin.Controller.Subtitles;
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

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void GetMetadataProviders_OptInRequiresExplicitLibrarySelection(bool includeDisabled)
        {
            var provider = new Mock<IRemoteMetadataProvider<Series, SeriesInfo>>();
            provider.As<ILibraryOptInMetadataProvider>();
            provider.SetupGet(p => p.Name).Returns("TVmaze");
            var item = new Series();
            var baseItemManager = Mock.Of<IBaseItemManager>(manager =>
                manager.IsMetadataFetcherEnabled(item, It.IsAny<TypeOptions>(), "TVmaze") == true);
            using var providerManager = GetProviderManager(baseItemManager: baseItemManager);
            AddParts(providerManager, metadataProviders: [provider.Object]);

            Assert.Empty(providerManager.GetMetadataProviders<Series>(item, new LibraryOptions(), includeDisabled));
            var options = new LibraryOptions { TypeOptions = [new TypeOptions { Type = "Series", MetadataFetchers = ["tvmaze"] }] };
            Assert.Same(provider.Object, Assert.Single(providerManager.GetMetadataProviders<Series>(item, options, includeDisabled)));
        }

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

        public static TheoryData<int, int[]?, int[]?, int?[]?, int[]> GetImageProvidersOrderData()
            => new()
            {
                { 3, null, null, null, new[] { 0, 1, 2 } }, // no order options set

                // library options ordering
                { 3, Array.Empty<int>(), null, null, new[] { 0, 1, 2 } }, // no order provided
                { 3, new[] { 1 }, null, null, new[] { 1, 0, 2 } }, // one item in order
                { 3, new[] { 2, 1, 0 }, null, null, new[] { 2, 1, 0 } }, // full reverse order

                // server options ordering
                { 3, null, Array.Empty<int>(), null, new[] { 0, 1, 2 } }, // no order provided
                { 3, null, new[] { 1 }, null, new[] { 1, 0, 2 } }, // one item in order
                { 3, null, new[] { 2, 1, 0 }, null, new[] { 2, 1, 0 } }, // full reverse order

                // IHasOrder ordering
                { 3, null, null, new int?[] { null, 1, null }, new[] { 1, 0, 2 } }, // one item with defined order
                { 3, null, null, new int?[] { 2, 1, 0 }, new[] { 2, 1, 0 } }, // full reverse order

                // multiple orders set
                { 3, new[] { 1 }, new[] { 2, 0, 1 }, null, new[] { 1, 0, 2 } }, // partial library order first, server order ignored
                { 3, new[] { 1 }, null, new int?[] { 2, 0, 1 }, new[] { 1, 2, 0 } }, // library order first, then orderby
                { 3, new[] { 2, 1, 0 }, new[] { 1, 2, 0 }, new int?[] { 2, 0, 1 }, new[] { 2, 1, 0 } }, // library order wins
            };

        [Theory]
        [MemberData(nameof(GetImageProvidersOrderData))]
        public void GetImageProviders_ProviderOrder_MatchesExpected(int providerCount, int[]? libraryOrder, int[]? serverOrder, int?[]? hasOrderOrder, int[] expectedOrder)
        {
            var item = new Movie();

            var nameProvider = new Func<int, string>(i => "Provider" + i);

            var providerList = new List<IImageProvider>();
            for (var i = 0; i < providerCount; i++)
            {
                var order = hasOrderOrder?[i];
                providerList.Add(MockIImageProvider<ILocalImageProvider>(nameProvider(i), item, order: order));
            }

            var libraryOptions = CreateLibraryOptions(item.GetType().Name, imageFetcherOrder: libraryOrder?.Select(nameProvider).ToArray());
            var serverConfiguration = CreateServerConfiguration(item.GetType().Name, imageFetcherOrder: serverOrder?.Select(nameProvider).ToArray());

            using var providerManager = GetProviderManager(serverConfiguration: serverConfiguration, libraryOptions: libraryOptions);
            AddParts(providerManager, imageProviders: providerList);

            var refreshOptions = new ImageRefreshOptions(Mock.Of<IDirectoryService>(MockBehavior.Strict));
            var actualProviders = providerManager.GetImageProviders(item, refreshOptions).ToList();

            Assert.Equal(providerList.Count, actualProviders.Count);
            var actualOrder = actualProviders.Select(i => providerList.IndexOf(i)).ToArray();
            Assert.Equal(expectedOrder, actualOrder);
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
            bool baseItemEnabled = true)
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
            baseItemManager.Setup(i => i.IsImageFetcherEnabled(item, It.IsAny<TypeOptions>(), providerName))
                .Returns(baseItemEnabled);

            using var providerManager = GetProviderManager(baseItemManager: baseItemManager.Object);
            AddParts(providerManager, imageProviders: new[] { provider });

            var actualProviders = providerManager.GetImageProviders(item, refreshOptions).ToArray();

            Assert.Equal(expected ? 1 : 0, actualProviders.Length);
        }

        public static TheoryData<string[], int[]?, int[]?, int[]?, int[]?, int?[]?, int[]> GetMetadataProvidersOrderData()
        {
            var l = nameof(ILocalMetadataProvider);
            var r = nameof(IRemoteMetadataProvider);
            return new()
            {
                { new[] { l, l, r, r }, null, null, null, null, null, new[] { 0, 1, 2, 3 } }, // no order options set

                // library options ordering
                { new[] { l, l, r, r }, Array.Empty<int>(), Array.Empty<int>(), null, null, null, new[] { 0, 1, 2, 3 } }, // no order provided
                // local only
                { new[] { r, l, l, l }, new[] { 2 }, null, null, null, null, new[] { 2, 0, 1, 3 } }, // one item in order
                { new[] { r, l, l, l }, new[] { 3, 2, 1 }, null, null, null, null, new[] { 3, 2, 1, 0 } }, // full reverse order
                // remote only
                { new[] { l, r, r, r }, null, new[] { 2 }, null, null, null, new[] { 2, 0, 1, 3 } }, // one item in order
                { new[] { l, r, r, r }, null, new[] { 3, 2, 1 }, null, null, null, new[] { 3, 2, 1, 0 } }, // full reverse order
                // local and remote, note that results will be interleaved (odd but expected)
                { new[] { l, l, r, r }, new[] { 1 }, new[] { 3 }, null, null, null, new[] { 1, 3, 0, 2 } }, // one item in each order
                { new[] { l, l, l, r, r, r }, new[] { 2, 1, 0 }, new[] { 5, 4, 3 }, null, null, null, new[] { 2, 5, 1, 4, 0, 3 } }, // full reverse order

                // // server options ordering
                { new[] { l, l, r, r }, null, null, Array.Empty<int>(), Array.Empty<int>(), null, new[] { 0, 1, 2, 3 } }, // no order provided
                // local only
                { new[] { r, l, l, l }, null, null, new[] { 2 }, null, null, new[] { 2, 0, 1, 3 } }, // one item in order
                { new[] { r, l, l, l }, null, null, new[] { 3, 2, 1 }, null, null, new[] { 3, 2, 1, 0 } }, // full reverse order
                // remote only
                { new[] { l, r, r, r }, null, null, null, new[] { 2 }, null, new[] { 2, 0, 1, 3 } }, // one item in order
                { new[] { l, r, r, r }, null, null, null, new[] { 3, 2, 1 }, null, new[] { 3, 2, 1, 0 } }, // full reverse order
                // local and remote, note that results will be interleaved (odd but expected)
                { new[] { l, l, r, r }, null, null, new[] { 1 }, new[] { 3 }, null, new[] { 1, 3, 0, 2 } }, // one item in each order
                { new[] { l, l, l, r, r, r }, null, null, new[] { 2, 1, 0 }, new[] { 5, 4, 3 }, null, new[] { 2, 5, 1, 4, 0, 3 } }, // full reverse order

                // IHasOrder ordering (not interleaved, doesn't care about types)
                { new[] { l, l, r, r }, null, null, null, null, new int?[] { 2, null, 1, null }, new[] { 2, 0, 1, 3 } }, // partially defined
                { new[] { l, l, r, r }, null, null, null, null, new int?[] { 3, 2, 1, 0 }, new[] { 3, 2, 1, 0 } }, // full reverse order

                // multiple orders set
                { new[] { l, l, l, r, r, r }, new[] { 1 }, new[] { 4 }, new[] { 2, 1, 0 }, new[] { 5, 4, 3 }, null, new[] { 1, 4, 0, 2, 3, 5 } }, // partial library order first, server order ignored
                { new[] { l, l, l }, new[] { 1 }, null, null, null, new int?[] { 2, 0, 1 }, new[] { 1, 2, 0 } }, // library order first, then orderby
                { new[] { l, l, l, r, r, r }, new[] { 2, 1, 0 }, new[] { 5, 4, 3 }, new[] { 1, 2, 0 }, new[] { 4, 5, 3 }, new int?[] { 5, 4, 1, 6, 3, 2 }, new[] { 2, 5, 4, 1, 0, 3 } }, // library order wins (with orderby between local/remote)
            };
        }

        [Theory]
        [MemberData(nameof(GetMetadataProvidersOrderData))]
        public void GetMetadataProviders_ProviderOrder_MatchesExpected(
            string[] providers,
            int[]? libraryLocalOrder,
            int[]? libraryRemoteOrder,
            int[]? serverLocalOrder,
            int[]? serverRemoteOrder,
            int?[]? hasOrderOrder,
            int[] expectedOrder)
        {
            var item = new MetadataTestItem();

            var nameProvider = new Func<int, string>(i => "Provider" + i);

            var providerList = new List<IMetadataProvider<MetadataTestItem>>();
            for (var i = 0; i < providers.Length; i++)
            {
                var order = hasOrderOrder?[i];
                providerList.Add(MockIMetadataProviderMapper<MetadataTestItem, MetadataTestItemInfo>(providers[i], nameProvider(i), order: order));
            }

            var libraryOptions = CreateLibraryOptions(
                item.GetType().Name,
                localMetadataReaderOrder: libraryLocalOrder?.Select(nameProvider).ToArray(),
                metadataFetcherOrder: libraryRemoteOrder?.Select(nameProvider).ToArray());
            var serverConfiguration = CreateServerConfiguration(
                item.GetType().Name,
                localMetadataReaderOrder: serverLocalOrder?.Select(nameProvider).ToArray(),
                metadataFetcherOrder: serverRemoteOrder?.Select(nameProvider).ToArray());

            var baseItemManager = new Mock<IBaseItemManager>(MockBehavior.Strict);
            baseItemManager.Setup(i => i.IsMetadataFetcherEnabled(item, It.IsAny<TypeOptions>(), It.IsAny<string>()))
                .Returns(true);

            using var providerManager = GetProviderManager(serverConfiguration: serverConfiguration, baseItemManager: baseItemManager.Object);
            AddParts(providerManager, metadataProviders: providerList);

            var actualProviders = providerManager.GetMetadataProviders<MetadataTestItem>(item, libraryOptions).ToList();

            Assert.Equal(providerList.Count, actualProviders.Count);
            var actualOrder = actualProviders.Select(i => providerList.IndexOf(i)).ToArray();
            Assert.Equal(expectedOrder, actualOrder);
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
            bool ownedItem = false)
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
            baseItemManager.Setup(i => i.IsMetadataFetcherEnabled(item, It.IsAny<TypeOptions>(), providerName))
                .Returns(baseItemEnabled);

            using var providerManager = GetProviderManager(baseItemManager: baseItemManager.Object);
            AddParts(providerManager, metadataProviders: new[] { provider });

            var actualProviders = providerManager.GetMetadataProviders<MetadataTestItem>(item, new LibraryOptions()).ToArray();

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

            var response = await SearchMovies([broken.Object, working.Object], "Broken", "Working");

            Assert.Equal("Match", Assert.Single(response.Results).Name);
            Assert.Equal([new("Broken", state), new("Working", RemoteSearchSourceState.Answered)], response.Sources);
        }

        [Fact]
        public async Task SearchAsync_DoesNotAsk_ADisabledProviderOrOneWithoutKey()
        {
            // The mocks are strict: a search on either of them throws.
            var disabled = SearchProvider("Disabled");
            var keyless = SearchProvider("Keyless");
            keyless.As<IKeyedMetadataProvider>().SetupGet(p => p.IsConfigured).Returns(false);
            var optIn = SearchProvider("Opt-in");
            optIn.As<ILibraryOptInMetadataProvider>();

            var response = await SearchMovies([disabled.Object, keyless.Object, optIn.Object], "Keyless");

            Assert.Empty(response.Results);
            Assert.Equal(
                [
                    new("Keyless", RemoteSearchSourceState.NotConfigured),
                    new("Disabled", RemoteSearchSourceState.Disabled),
                    new("Opt-in", RemoteSearchSourceState.Disabled)
                ],
                response.Sources);
        }

        private static Mock<IRemoteMetadataProvider<Movie, MovieInfo>> SearchProvider(string name)
        {
            var provider = new Mock<IRemoteMetadataProvider<Movie, MovieInfo>>(MockBehavior.Strict);
            provider.SetupGet(p => p.Name).Returns(name);
            return provider;
        }

        private static async Task<RemoteSearchResponse> SearchMovies(IMetadataProvider[] providers, params string[] enabled)
        {
            var flags = new Mock<IBaseItemManager>(MockBehavior.Strict);
            flags.Setup(f => f.IsMetadataFetcherEnabled(It.IsAny<BaseItem>(), It.IsAny<TypeOptions>(), It.IsAny<string>()))
                .Returns((BaseItem _, TypeOptions _, string name) => enabled.Contains(name));
            var root = new AggregateFolder { Id = Guid.NewGuid() };
            var movie = new Movie { Id = Guid.NewGuid(), ParentId = root.Id, Path = "/media/film.mkv" };
            var lookup = new Mock<IItemLookupService>(MockBehavior.Strict);
            lookup.Setup(l => l.GetItemById(root.Id)).Returns(root);
            lookup.Setup(l => l.GetItemById(movie.Id)).Returns(movie);
            using var manager = GetProviderManager(
                baseItemManager: flags.Object,
                itemLookup: lookup.Object,
                libraryOptions: new LibraryOptions { TypeOptions = [new TypeOptions { Type = nameof(Movie), MetadataFetchers = enabled }] });
            AddParts(manager, metadataProviders: providers);
            return await ((IRemoteSearchManager)manager).SearchAsync<Movie, MovieInfo>(
                new RemoteSearchQuery<MovieInfo> { ItemId = movie.Id, SearchInfo = new MovieInfo() },
                TestContext.Current.CancellationToken);
        }

        [Fact]
        public async Task RemoteSearch_UsesEachReferencedLibraryProviderSet_WhenTheProviderCacheIsWarm()
        {
            var root = new AggregateFolder { Id = Guid.NewGuid() };
            var films = new Folder { Id = Guid.NewGuid(), ParentId = root.Id, Path = "/media/films" };
            var animation = new Folder { Id = Guid.NewGuid(), ParentId = root.Id, Path = "/media/animation" };
            var first = new Movie { Id = Guid.NewGuid(), ParentId = films.Id, Path = "/media/films/first.mkv" };
            var second = new Movie { Id = Guid.NewGuid(), ParentId = animation.Id, Path = "/media/animation/second.mkv" };
            var lookup = new Mock<IItemLookupService>(MockBehavior.Strict);
            foreach (var item in new BaseItem[] { root, films, animation, first, second })
            {
                lookup.Setup(l => l.GetItemById(item.Id)).Returns(item);
            }

            var options = new Mock<ILibraryItemOptions>(MockBehavior.Strict);
            options.Setup(o => o.GetLibraryOptions(first)).Returns(Options("Film metadata"));
            options.Setup(o => o.GetLibraryOptions(second)).Returns(Options("Animation metadata"));
            var flags = new Mock<IBaseItemManager>(MockBehavior.Strict);
            flags.Setup(f => f.IsMetadataFetcherEnabled(It.IsAny<BaseItem>(), It.IsAny<TypeOptions>(), It.IsAny<string>())).Returns(true);
            var filmProvider = Provider("Film metadata");
            var animationProvider = Provider("Animation metadata");
            using var manager = GetProviderManager(baseItemManager: flags.Object, itemLookup: lookup.Object, itemOptions: options.Object);
            AddParts(manager, metadataProviders: [filmProvider, animationProvider]);

            Assert.Equal("Film metadata", Assert.Single(await Search(first)).SearchProviderName);
            Assert.Equal("Animation metadata", Assert.Single(await Search(second)).SearchProviderName);
            Assert.Equal("Film metadata", Assert.Single(await Search(first)).SearchProviderName);

            Task<IEnumerable<RemoteSearchResult>> Search(Movie movie)
                => manager.GetRemoteSearchResults<Movie, MovieInfo>(
                    new RemoteSearchQuery<MovieInfo> { ItemId = movie.Id, SearchInfo = new MovieInfo() },
                    TestContext.Current.CancellationToken);

            static LibraryOptions Options(string provider)
                => new() { TypeOptions = [new TypeOptions { Type = nameof(Movie), MetadataFetchers = [provider] }] };

            static IRemoteMetadataProvider<Movie, MovieInfo> Provider(string name)
            {
                var provider = new Mock<IRemoteMetadataProvider<Movie, MovieInfo>>(MockBehavior.Strict);
                provider.SetupGet(p => p.Name).Returns(name);
                provider.Setup(p => p.GetSearchResults(It.IsAny<MovieInfo>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(() => new[] { new RemoteSearchResult { Name = name } });
                return provider.Object;
            }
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

        private static LibraryOptions CreateLibraryOptions(
            string typeName,
            string[]? imageFetcherOrder = null,
            string[]? localMetadataReaderOrder = null,
            string[]? metadataFetcherOrder = null)
        {
            var libraryOptions = new LibraryOptions
            {
                LocalMetadataReaderOrder = localMetadataReaderOrder
            };

            // only create type options if populating it with something
            if (imageFetcherOrder is not null || metadataFetcherOrder is not null)
            {
                imageFetcherOrder ??= Array.Empty<string>();
                metadataFetcherOrder ??= Array.Empty<string>();

                libraryOptions.TypeOptions = new[]
                {
                    new TypeOptions
                    {
                        Type = typeName,
                        ImageFetcherOrder = imageFetcherOrder,
                        MetadataFetcherOrder = metadataFetcherOrder
                    }
                };
            }

            return libraryOptions;
        }

        private static ServerConfiguration CreateServerConfiguration(
            string typeName,
            string[]? imageFetcherOrder = null,
            string[]? localMetadataReaderOrder = null,
            string[]? metadataFetcherOrder = null)
        {
            var serverConfiguration = new ServerConfiguration();

            // only create type options if populating it with something
            if (imageFetcherOrder is not null || localMetadataReaderOrder is not null || metadataFetcherOrder is not null)
            {
                imageFetcherOrder ??= Array.Empty<string>();
                localMetadataReaderOrder ??= Array.Empty<string>();
                metadataFetcherOrder ??= Array.Empty<string>();

                serverConfiguration.MetadataOptions = new[]
                {
                    new MetadataOptions
                    {
                        ItemType = typeName,
                        ImageFetcherOrder = imageFetcherOrder,
                        LocalMetadataReaderOrder = localMetadataReaderOrder,
                        MetadataFetcherOrder = metadataFetcherOrder
                    }
                };
            }

            return serverConfiguration;
        }

        private static ProviderManager GetProviderManager(
            ServerConfiguration? serverConfiguration = null,
            LibraryOptions? libraryOptions = null,
            IBaseItemManager? baseItemManager = null,
            IItemLookupService? itemLookup = null,
            ILibraryItemOptions? itemOptions = null)
        {
            var serverConfigurationManager = new Mock<IServerConfigurationManager>(MockBehavior.Strict);
            serverConfigurationManager.Setup(i => i.Configuration)
                .Returns(serverConfiguration ?? new ServerConfiguration());

            if (itemOptions is null)
            {
                var options = new Mock<ILibraryItemOptions>(MockBehavior.Strict);
                options.Setup(i => i.GetLibraryOptions(It.IsAny<BaseItem>()))
                    .Returns(libraryOptions ?? new LibraryOptions());
                itemOptions = options.Object;
            }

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
                Mock.Of<ILibraryOptionsStore>(),
                Mock.Of<IHttpClientFactory>(),
                Mock.Of<ISubtitleManager>(),
                serverConfigurationManager.Object,
                Mock.Of<ILibraryMonitor>(),
                _logger,
                Mock.Of<IFileSystem>(),
                Mock.Of<IServerApplicationPaths>(),
                itemOptions,
                repository,
                itemLookup,
                Mock.Of<ILibraryScanCoordinator>(),
                baseItemManager!,
                Mock.Of<ILyricManager>(),
                Mock.Of<IRemoteImageSource>(),
                Mock.Of<IMediaSegmentManager>(),
                Mock.Of<ISimilarItemsManager>(),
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
