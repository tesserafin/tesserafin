using System;
using AutoFixture;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller;
using Tesserafin.Controller.Channels;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.LiveTv;
using Tesserafin.Controller.Persistence;
using Tesserafin.Controller.Providers;
using Tesserafin.Controller.Sorting;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.IO;
using Tesserafin.Naming.Common;
using Tesserafin.Server.Core.Library;

namespace Tesserafin.Server.Implementations.Tests.Library;

internal static class LibraryWriteFixture
{
    public static IItemWriteCommands Register(IFixture fixture)
    {
        var configuration = fixture.Create<IServerConfigurationManager>();
        if (configuration.GetConfiguration("metadata") is not MetadataConfiguration)
        {
            Mock.Get(configuration).Setup(c => c.GetConfiguration("metadata")).Returns(new MetadataConfiguration());
        }

        var store = fixture.Create<ILibraryOptionsStore>();
        if (store is Moq.IMocked<ILibraryOptionsStore> mocked && store.Get("/") is null)
        {
            mocked.Mock.Setup(s => s.Get(It.IsAny<string>())).Returns(new LibraryOptions());
        }

        fixture.Inject<IItemQueryScopeService>(new ItemQueryScopeService(
            fixture.Create<IItemLookupService>(),
            fixture.Create<IItemAccessService>(),
            fixture.Create<IUserViewCatalog>(),
            fixture.Create<IItemSortService>(),
            fixture.Create<IUserRootFolderProvider>(),
            fixture.Create<IStandaloneVisibilityService>()));
        var options = new LibraryItemOptions(fixture.Create<ICollectionFolderResolver>(), fixture.Create<IItemLookupService>(), fixture.Create<IUserRootFolderProvider>(), configuration, fixture.Create<IFileSystem>(), store, fixture.Create<IItemRepository>());
        fixture.Inject<ILibraryItemOptions>(options);
        var resolution = new ItemResolutionService(configuration, fixture.Create<IFileSystem>(), options, fixture.Create<IItemLookupService>(), fixture.Create<NamingOptions>(), NullLogger<ItemResolutionService>.Instance, NullLoggerFactory.Instance, fixture.Create<IDirectoryService>(), fixture.Create<DotIgnoreIgnoreRule>(), fixture.Create<IItemReadServices>());
        fixture.Inject<IItemResolutionService>(resolution);
        var versions = new ItemVersionGraphPlanner(resolution, options, fixture.Create<IItemLookupService>(), fixture.Create<ILinkedChildrenService>());
        fixture.Inject(versions);
        var namedItems = new NamedItemIdentity(configuration, fixture.Create<IFileSystem>());
        var catalog = new NamedItemCatalog(namedItems, fixture.Create<IItemLookupService>(), fixture.Create<ILinkedChildrenService>());
        fixture.Inject<INamedItemCatalog>(catalog);
        var writes = new ItemWriteCommands(versions, fixture.Create<IItemPersistenceService>(), fixture.Create<IItemCacheStore>(), fixture.Create<IItemLookupService>(), fixture.Create<ILinkedChildrenService>(), fixture.Create<IItemMetadataExporter>(), fixture.Create<IFileSystem>(), fixture.Create<IItemChangePublisher>(), new ActiveRecordings(), catalog, namedItems, resolution, fixture.Create<IItemRepository>(), options, new FolderChildReconciler(fixture.Create<IItemLookupService>(), LibraryWriteFixture.CreateDeletionPolicy(), NullLogger<FolderChildReconciler>.Instance), CreateCollectionMembershipResolver(), fixture.Create<IItemStore>(), Mock.Of<IUserDataManager>(), NullLogger<ItemWriteCommands>.Instance);
        fixture.Inject<IItemWriteCommands>(writes);
        return writes;
    }

    /// <summary>Creates the production deletion policy with no channel and no recording in progress.</summary>
    /// <returns>The policy.</returns>
    internal static ItemDeletionPolicy CreateDeletionPolicy()
        => new(new Lazy<IChannelManager>(Mock.Of<IChannelManager>), new ActiveRecordings(), new Lazy<ICollectionFolderResolver>(Mock.Of<ICollectionFolderResolver>));

    internal static CollectionFolderMembershipResolver CreateCollectionMembershipResolver()
        => new(Mock.Of<ILibraryRootFolderProvider>(), Mock.Of<IItemRepository>(), Mock.Of<IItemLookupService>(), Mock.Of<IFileSystem>(), Mock.Of<IServerConfigurationManager>(c => c.ApplicationPaths == Mock.Of<IServerApplicationPaths>(p => p.VirtualDataPath == "%DataPath%" && p.DataPath == "/data" && p.VirtualInternalMetadataPath == "%MetadataPath%" && p.InternalMetadataPath == "/metadata")), NullLogger<CollectionFolderMembershipResolver>.Instance);
}
