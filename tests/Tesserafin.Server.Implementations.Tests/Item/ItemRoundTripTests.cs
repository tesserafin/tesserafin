using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Dto;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;
using Tesserafin.Server.Core.Data;
using Tesserafin.Server.Implementations.Item;
using Tesserafin.Server.Implementations.Tests.Data;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Item;

/// <summary>
/// An item read back from the database is the item that was saved.
/// </summary>
public sealed class ItemRoundTripTests : IDisposable
{
    private readonly MigratedSqliteDatabase _database = new();
    private readonly ItemPersistenceService _writes;
    private readonly BaseItemRepository _reads;

    public ItemRoundTripTests()
    {
        var host = new Mock<IServerApplicationHost>();
        host.Setup(h => h.ReverseVirtualPath(It.IsAny<string>())).Returns((string path) => path);
        host.Setup(h => h.ExpandVirtualPath(It.IsAny<string>())).Returns((string path) => path);
        var configuration = new Mock<IServerConfigurationManager>();
        configuration.Setup(c => c.Configuration).Returns(new ServerConfiguration());
        var services = Mock.Of<IItemReadServices>();
        _writes = new ItemPersistenceService(_database.Factory(), host.Object, NullLogger<ItemPersistenceService>.Instance, services);
        _reads = new BaseItemRepository(_database.Factory(), host.Object, new ItemTypeLookup(), configuration.Object, NullLogger<BaseItemRepository>.Instance, services);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Images_KeepTheirOrder()
    {
        var movie = new Movie { Id = Guid.NewGuid(), Name = "Film", ImageInfos = Backdrops(0, 12) };

        _writes.SaveItems([movie], TestContext.Current.CancellationToken);
        Assert.Equal(Paths(movie), Paths(Read(movie)));

        // The user moves the last one to the front, then the item is saved with one more.
        movie.ImageInfos = [movie.ImageInfos[^1], .. movie.ImageInfos[..^1]];
        await _writes.SaveImagesAsync(movie.Id, movie.ImageInfos, TestContext.Current.CancellationToken);
        Assert.Equal(Paths(movie), Paths(Read(movie)));

        movie.ImageInfos = [.. movie.ImageInfos, .. Backdrops(12, 1)];
        _writes.SaveItems([movie], TestContext.Current.CancellationToken);
        Assert.Equal(Paths(movie), Paths(Read(movie)));
    }

    [Fact]
    public void ItemReadWithoutItsParts_IsNotSaved()
    {
        var movie = new Movie { Id = Guid.NewGuid(), Name = "Film", ImageInfos = Backdrops(0, 1), LockedFields = [MetadataField.Name] };
        movie.SetProviderId(MetadataProvider.Imdb, "tt1");
        _writes.SaveItems([movie], TestContext.Current.CancellationToken);

        var part = Assert.Single(_reads.GetItemList(new InternalItemsQuery { ItemIds = [movie.Id], DtoOptions = new DtoOptions(false) { EnableImages = false } }));
        Assert.Equal(ItemParts.ProviderIds | ItemParts.LockedFields | ItemParts.Images, part.PartsLeftOut);
        Assert.Throws<InvalidOperationException>(() => _writes.SaveItems([part], TestContext.Current.CancellationToken));

        var whole = Read(movie);
        Assert.Equal(ItemParts.None, whole.PartsLeftOut);
        Assert.Equal("tt1", whole.GetProviderId(MetadataProvider.Imdb));
        Assert.Equal([MetadataField.Name], whole.LockedFields);
        Assert.Single(whole.ImageInfos);
        _writes.SaveItems([whole], TestContext.Current.CancellationToken);
    }

    private static ItemImageInfo[] Backdrops(int first, int count)
        => Enumerable.Range(first, count)
            .Select(i => new ItemImageInfo { Path = $"/backdrop{i}.jpg", Type = ImageType.Backdrop, DateModified = DateTime.UnixEpoch })
            .ToArray();

    private static string[] Paths(BaseItem item) => item.ImageInfos.Select(image => image.Path).ToArray();

    private BaseItem Read(BaseItem item) => _reads.RetrieveItem(item.Id)!;
}
