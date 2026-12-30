using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Lyrics;
using Tesserafin.Controller.Providers;
using Tesserafin.Controller.Subtitles;
using Tesserafin.Model.Globalization;
using Tesserafin.Model.IO;
using Tesserafin.Model.Lyrics;
using Tesserafin.Naming.Common;
using Tesserafin.Providers.Lyric;
using Tesserafin.Providers.Subtitles;
using Xunit;

namespace Tesserafin.Providers.Tests;

/// <summary>
/// A search that a person starts sends the details of a title to other servers, like the automatic one.
/// </summary>
public sealed class OfflineLibrarySearchTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Subtitles_AreSearchedOnlineOnlyWhenTheLibraryMay(bool mayGoOnline)
    {
        var movie = new Movie { Id = Guid.NewGuid(), Name = "Film", Path = "film.mkv" };
        var provider = new Mock<ISubtitleProvider>();
        provider.Setup(p => p.SupportedMediaTypes).Returns([VideoContentType.Movie]);
        provider.Setup(p => p.Search(It.IsAny<SubtitleSearchRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var manager = new SubtitleManager(
            new Lazy<IProviderManager>(),
            Mock.Of<ILibraryItemOptions>(o => o.MayGoOnline(movie) == mayGoOnline),
            Mock.Of<IServerApplicationPaths>(),
            NullLogger<SubtitleManager>.Instance,
            Mock.Of<IFileSystem>(),
            Mock.Of<ILibraryMonitor>(),
            Mock.Of<IMediaSourceManager>(),
            Mock.Of<ILocalizationManager>(),
            [provider.Object],
            new NamingOptions());

        await manager.SearchSubtitles(movie, "eng", null, false, TestContext.Current.CancellationToken);

        provider.Verify(p => p.Search(It.IsAny<SubtitleSearchRequest>(), It.IsAny<CancellationToken>()), Times.Exactly(mayGoOnline ? 1 : 0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Lyrics_AreSearchedOnlineOnlyWhenTheLibraryMay(bool mayGoOnline)
    {
        var song = new Audio { Id = Guid.NewGuid(), Name = "Song", Path = "song.flac" };
        var provider = new Mock<ILyricProvider>();
        provider.Setup(p => p.Name).Returns("Lyrics");
        provider.Setup(p => p.SearchAsync(It.IsAny<LyricSearchRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var manager = new LyricManager(
            new Lazy<IProviderManager>(),
            Mock.Of<ILibraryItemOptions>(o => o.MayGoOnline(song) == mayGoOnline),
            Mock.Of<IServerApplicationPaths>(),
            NullLogger<LyricManager>.Instance,
            Mock.Of<IFileSystem>(),
            Mock.Of<ILibraryMonitor>(),
            Mock.Of<IMediaSourceManager>(),
            [provider.Object],
            []);

        await manager.SearchLyricsAsync(song, false, TestContext.Current.CancellationToken);

        provider.Verify(p => p.SearchAsync(It.IsAny<LyricSearchRequest>(), It.IsAny<CancellationToken>()), Times.Exactly(mayGoOnline ? 1 : 0));
    }
}
