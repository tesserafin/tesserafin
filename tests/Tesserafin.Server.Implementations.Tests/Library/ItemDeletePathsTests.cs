using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Moq;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Model.IO;
using Tesserafin.Server.Core.Library;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Library;

public sealed class ItemDeletePathsTests
{
    private static readonly string _directory = Path.Combine(Path.GetTempPath(), "library", "Film (2020)");

    [Fact]
    public void VideoAloneInItsFolder_DeletesTheFolder_WithoutTouchingTheFileSystem()
    {
        var files = new Mock<IFileSystem>(MockBehavior.Strict);
        var movie = new Movie { Path = Path.Combine(_directory, "Film.mkv"), IsInMixedFolder = false };

        var paths = ItemDeletePaths.Resolve(movie, files.Object).ToArray();

        var path = Assert.Single(paths);
        Assert.Equal(_directory, path.FullName);
        Assert.True(path.IsDirectory);
    }

    [Fact]
    public void VideoInAMixedFolder_DeletesTheFileFirst_ThenOnlyTheSidecarsSharingItsName()
    {
        var file = Path.Combine(_directory, "Film.mkv");
        var nfo = Path.Combine(_directory, "film.nfo");
        var poster = Path.Combine(_directory, "Film-poster.jpg");
        var other = Path.Combine(_directory, "Other.nfo");
        IReadOnlyList<string>? extensions = null;
        var files = new Mock<IFileSystem>(MockBehavior.Strict);
        files.Setup(f => f.GetFileSystemInfo(file)).Returns(new FileSystemMetadata { FullName = file });
        files.Setup(f => f.GetFiles(_directory, It.IsAny<IReadOnlyList<string>>(), false, false))
            .Callback((string _, IReadOnlyList<string> requested, bool _, bool _) => extensions = requested)
            .Returns([new FileSystemMetadata { FullName = nfo }, new FileSystemMetadata { FullName = poster }, new FileSystemMetadata { FullName = other }]);
        var movie = new Movie { Path = file, IsInMixedFolder = true };

        var paths = ItemDeletePaths.Resolve(movie, files.Object).Select(p => p.FullName).ToArray();

        Assert.Equal([file, nfo, poster], paths);
        Assert.NotNull(extensions);
        Assert.Contains(".nfo", extensions);
        Assert.Contains(".srt", extensions);
        Assert.Contains(".elrc", extensions);
        Assert.All(BaseItem.SupportedImageExtensions, extension => Assert.Contains(extension, extensions));
        Assert.DoesNotContain(".mkv", extensions);
    }

    [Fact]
    public void EpisodeAloneInItsFolder_DeletesOnlyItsFile_NeverTheSeasonFolder()
    {
        var file = Path.Combine(_directory, "S01E01.mkv");
        var files = new Mock<IFileSystem>(MockBehavior.Strict);
        var episode = new Episode { Path = file, IsInMixedFolder = false };

        var path = Assert.Single(ItemDeletePaths.Resolve(episode, files.Object));

        Assert.Equal(file, path.FullName);
        Assert.False(path.IsDirectory);
    }

    [Fact]
    public void Folder_DeletesItsPath_WithoutASidecarScan()
    {
        var folder = new Folder { Path = _directory, IsInMixedFolder = true };
        var files = new Mock<IFileSystem>(MockBehavior.Strict);
        files.Setup(f => f.GetFileSystemInfo(_directory)).Returns(new FileSystemMetadata { FullName = _directory, IsDirectory = true });

        var path = Assert.Single(ItemDeletePaths.Resolve(folder, files.Object));

        Assert.Equal(_directory, path.FullName);
        Assert.True(path.IsDirectory);
    }

    [Fact]
    public void Entities_NoLongerDecideTheirDeletePaths()
    {
        foreach (var type in new[] { typeof(BaseItem), typeof(Video), typeof(Episode) })
        {
            Assert.Null(type.GetMethod("GetDeletePaths"));
        }
    }
}
