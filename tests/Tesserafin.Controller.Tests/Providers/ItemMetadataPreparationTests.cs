using System;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.IO;
using Xunit;

namespace Tesserafin.Controller.Tests.Providers;

/// <summary>
/// Preparing an item's metadata before the providers run lives in one place; the entities no longer
/// carry a pre-refresh hook.
/// </summary>
public sealed class ItemMetadataPreparationTests
{
    private readonly Mock<IItemNamingService> _naming = new();
    private readonly Mock<IServerApplicationPaths> _paths = new();

    public ItemMetadataPreparationTests()
    {
        _naming.Setup(n => n.ParseName(It.IsAny<string>())).Returns(new ItemLookupInfo());
        _paths.SetupGet(p => p.GenrePath).Returns("/data/genres");
    }

    [Fact]
    public void Item_TakesItsNameFromItsFile_WhenItHasNone()
    {
        var item = new Folder { Path = "/media/Holiday.Clips" };

        Assert.True(Prepare(item));
        Assert.Equal("Holiday", item.Name);
        Assert.False(Prepare(item));
    }

    [Fact]
    public void ByNameItem_FollowsItsMovedStoreFolder()
    {
        var genre = new Genre { Name = "Jazz", Path = "/old/genres/Jazz" };

        Assert.True(Prepare(genre));
        Assert.Equal("/data/genres/Jazz", genre.Path);
    }

    [Fact]
    public void Movie_TakesItsYearFromItsName_ThenFromItsFolder()
    {
        _naming.Setup(n => n.ParseName("Heat")).Returns(new ItemLookupInfo());
        _naming.Setup(n => n.ParseName("Heat (1995)")).Returns(new ItemLookupInfo { Year = 1995 });
        var movie = new Movie { Name = "Heat", Path = "/movies/Heat (1995)/heat.mkv" };

        Assert.True(Prepare(movie));
        Assert.Equal(1995, movie.ProductionYear);
    }

    [Fact]
    public void MovieInAMixedFolder_DoesNotTakeTheFolderYear()
    {
        _naming.Setup(n => n.ParseName("Heat (1995)")).Returns(new ItemLookupInfo { Year = 1995 });
        var movie = new Movie { Name = "Heat", Path = "/movies/Heat (1995)/heat.mkv", IsInMixedFolder = true };

        Assert.False(Prepare(movie));
        Assert.Null(movie.ProductionYear);
    }

    [Fact]
    public void Series_TakesItsYearFromItsNameOnly()
    {
        _naming.Setup(n => n.ParseName("Lost (2004)")).Returns(new ItemLookupInfo { Year = 2004 });
        var named = new Series { Name = "Lost (2004)" };
        var unnamed = new Series { Name = "Lost", Path = "/tv/Lost (2004)" };

        Assert.True(Prepare(named));
        Assert.Equal(2004, named.ProductionYear);
        Assert.False(Prepare(unnamed));
        Assert.Null(unnamed.ProductionYear);
    }

    [Fact]
    public void Episode_FillsItsNumbersFromItsPath_UnlessLocked()
    {
        _naming.Setup(n => n.FillMissingEpisodeNumbersFromPath(It.IsAny<Episode>(), true)).Returns(true);

        Assert.True(Prepare(new Episode { Name = "Pilot" }, replaceAllMetadata: true));
        Assert.False(Prepare(new Episode { Name = "Pilot", IsLocked = true }, replaceAllMetadata: true));
        _naming.Verify(n => n.FillMissingEpisodeNumbersFromPath(It.IsAny<Episode>(), true), Times.Once);
    }

    [Fact]
    public void Episode_NumberingFailure_IsLoggedNotThrown()
    {
        _naming.Setup(n => n.FillMissingEpisodeNumbersFromPath(It.IsAny<Episode>(), It.IsAny<bool>())).Throws<InvalidOperationException>();

        Assert.False(Prepare(new Episode { Name = "Pilot" }));
    }

    [Fact]
    public void UserRoot_NamedDefault_IsRenamedMediaFolders()
    {
        var root = new UserRootFolder { Name = "default" };

        Assert.True(Prepare(root));
        Assert.Equal("Media Folders", root.Name);
    }

    [Fact]
    public void AggregateFolder_ReportsAndClearsItsPendingLocationChange()
    {
        var root = new AggregateFolder { Name = "root", PhysicalLocationsChanged = true };

        Assert.True(Prepare(root));
        Assert.False(root.PhysicalLocationsChanged);
        Assert.False(Prepare(root));
    }

    [Fact]
    public void Season_TakesAMissingNumberFromItsPath()
    {
        _naming.Setup(n => n.GetSeasonNumberFromPath("/tv/Lost/Season 2", null)).Returns(2);
        var season = new Season { Name = "Season 2", Path = "/tv/Lost/Season 2" };

        Assert.True(ItemMetadataPreparation.PrepareSeason(season, false, Services(), Mock.Of<IItemLookupService>()));
        Assert.Equal(2, season.IndexNumber);
    }

    [Fact]
    public void Entities_NoLongerCarryAPreRefreshHook()
    {
        Assert.Null(typeof(BaseItem).GetMethod("BeforeMetadataRefresh"));
        Assert.Null(typeof(Season).GetMethod("BeforeMetadataRefresh"));
    }

    private bool Prepare(BaseItem item, bool replaceAllMetadata = false)
        => ItemMetadataPreparation.Prepare(item, replaceAllMetadata, Services());

    private MetadataRefreshServices Services()
        => new(Mock.Of<IFileSystem>(), _paths.Object, _naming.Object, NullLogger.Instance);
}
