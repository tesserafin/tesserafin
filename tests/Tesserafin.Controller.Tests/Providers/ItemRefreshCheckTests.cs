using System;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.IO;
using Xunit;

namespace Tesserafin.Controller.Tests.Providers;

/// <summary>
/// The refresh check lives in one place; the entities no longer decide whether they need a refresh.
/// </summary>
public sealed class ItemRefreshCheckTests
{
    private readonly Mock<IServerApplicationPaths> _paths = new();

    public ItemRefreshCheckTests()
    {
        _paths.SetupGet(p => p.GenrePath).Returns("/data/genres");
        _paths.SetupGet(p => p.ArtistsPath).Returns("/data/artists");
    }

    [Fact]
    public void ByNameItem_IsRefreshed_WhenItsStoreFolderMoved()
    {
        var genre = new Genre { Path = "/old/genres/Jazz" };

        Assert.True(ItemRefreshCheck.RequiresRefresh(genre, Services()));
        Assert.Equal("/data/genres/Jazz", ItemRefreshCheck.GetRebasedByNamePath(genre, Mock.Of<IFileSystem>(), _paths.Object));
    }

    [Fact]
    public void ByNameItem_IsNotRefreshed_WhenItsStoreFolderIsCurrent()
    {
        Assert.False(ItemRefreshCheck.RequiresRefresh(new Genre { Path = "/data/genres/Jazz" }, Services()));
    }

    [Fact]
    public void ArtistFolder_IsNotRebasedIntoTheArtistStore()
    {
        var artist = new MusicArtist { Path = "/music/Miles Davis", ParentId = Guid.NewGuid(), RunTimeTicks = 1 };

        Assert.False(artist.IsAccessedByName);
        Assert.Null(ItemRefreshCheck.GetRebasedByNamePath(artist, Mock.Of<IFileSystem>(), _paths.Object));
        Assert.False(ItemRefreshCheck.RequiresRefresh(artist, Services()));
    }

    [Fact]
    public void FolderTotallingRunTime_IsRefreshed_UntilItHasOne()
    {
        Assert.True(ItemRefreshCheck.RequiresRefresh(new MusicAlbum(), Services()));
        Assert.False(ItemRefreshCheck.RequiresRefresh(new MusicAlbum { RunTimeTicks = 1 }, Services()));
        Assert.False(ItemRefreshCheck.RequiresRefresh(new Folder(), Services()));
    }

    [Fact]
    public void Item_IsRefreshed_OnlyWhenItsFileChanged()
    {
        var item = new MusicAlbum { Path = "/music/album", DateModified = DateTime.UnixEpoch, RunTimeTicks = 1 };
        var fileSystem = new Mock<IFileSystem>();
        fileSystem.Setup(fs => fs.GetFileSystemInfo(item.Path))
            .Returns(new FileSystemMetadata { Exists = true, LastWriteTimeUtc = DateTime.UnixEpoch });

        Assert.False(ItemRefreshCheck.RequiresRefresh(item, Services(fileSystem.Object)));

        fileSystem.Setup(fs => fs.GetFileSystemInfo(item.Path))
            .Returns(new FileSystemMetadata { Exists = true, LastWriteTimeUtc = DateTime.UnixEpoch.AddMinutes(1) });

        Assert.True(ItemRefreshCheck.RequiresRefresh(item, Services(fileSystem.Object)));
    }

    [Fact]
    public void AggregateFolder_IsRefreshed_WhileItsLocationChangeIsPending()
    {
        var root = new AggregateFolder { PhysicalLocationsChanged = true };

        Assert.True(ItemRefreshCheck.RequiresRefresh(root, Services()));
    }

    [Fact]
    public void Entities_NoLongerDecideTheirRefresh()
    {
        Assert.Null(typeof(BaseItem).GetMethod("RequiresRefresh"));
    }

    private MetadataRefreshServices Services(IFileSystem? fileSystem = null)
        => new(fileSystem ?? Mock.Of<IFileSystem>(), _paths.Object, Mock.Of<IItemNamingService>(), NullLogger.Instance);
}
