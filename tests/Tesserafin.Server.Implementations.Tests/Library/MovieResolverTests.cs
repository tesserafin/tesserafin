using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Moq;
using Tesserafin.Controller;
using Tesserafin.Controller.Drawing;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Providers;
using Tesserafin.Controller.Resolvers;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.IO;
using Tesserafin.Naming.Common;
using Tesserafin.Naming.Video;
using Tesserafin.Server.Core.Library.Resolvers.Movies;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Library;

public class MovieResolverTests
{
    private static readonly NamingOptions _namingOptions = new();
    private static readonly VideoListResolver _videoListResolver = new(_namingOptions);

    [Fact]
    public void Resolve_GivenLocalAlternateVersion_ResolvesToVideo()
    {
        var movieResolver = new MovieResolver(Mock.Of<IImageProcessor>(), Mock.Of<ILogger<MovieResolver>>(), _namingOptions, Mock.Of<IDirectoryService>(), _videoListResolver);
        var itemResolveArgs = new ItemResolveArgs(
            Mock.Of<IServerApplicationPaths>(),
            null)
        {
            Parent = null,
            FileInfo = new FileSystemMetadata
            {
                FullName = "/movies/Black Panther (2018)/Black Panther (2018) - 1080p 3D.mk3d"
            }
        };

        Assert.NotNull(movieResolver.Resolve(itemResolveArgs));
    }

    [Fact]
    public void ResolveMultiple_GivenTvShowsCollection_CreatesEpisodeItems()
    {
        // For a tvshows collection, the multi-version grouping must still produce
        // Episode BaseItems (not generic Video) so downstream metadata fetching
        // and series-aware logic apply.
        var movieResolver = new MovieResolver(Mock.Of<IImageProcessor>(), Mock.Of<ILogger<MovieResolver>>(), _namingOptions, Mock.Of<IDirectoryService>(), _videoListResolver);

        var parent = new Folder { Path = "/TV/Show/Season 1" };
        var files = new List<FileSystemMetadata>
        {
            new() { FullName = "/TV/Show/Season 1/Show - S01E01 - 1080p.mkv", Name = "Show - S01E01 - 1080p.mkv", IsDirectory = false },
            new() { FullName = "/TV/Show/Season 1/Show - S01E01 - 720p.mkv", Name = "Show - S01E01 - 720p.mkv", IsDirectory = false },
            new() { FullName = "/TV/Show/Season 1/Show - S01E02.mkv", Name = "Show - S01E02.mkv", IsDirectory = false }
        };

        var result = movieResolver.ResolveMultiple(parent, files, CollectionType.tvshows, Mock.Of<IDirectoryService>());

        Assert.NotNull(result);
        Assert.Equal(2, result.Items.Count);
        Assert.All(result.Items, item => Assert.IsType<Episode>(item));

        // The S01E01 item should have one alternate version
        var s01e01 = result.Items.Find(i => i.Path.Contains("S01E01", System.StringComparison.Ordinal));
        Assert.NotNull(s01e01);
        Assert.Single(((Video)s01e01).LocalAlternateVersions);
    }

    [Fact]
    public void ResolveMultiple_GivenMoviesCollection_CreatesMovieItems()
    {
        // For a movies collection, the multi-version grouping must produce Movie
        // BaseItems (not generic Video) so downstream movie-specific logic applies.
        var movieResolver = new MovieResolver(Mock.Of<IImageProcessor>(), Mock.Of<ILogger<MovieResolver>>(), _namingOptions, Mock.Of<IDirectoryService>(), _videoListResolver);

        var parent = new Folder { Path = "/movies/Inception (2010)" };
        var files = new List<FileSystemMetadata>
        {
            new() { FullName = "/movies/Inception (2010)/Inception (2010) - 1080p.mkv", Name = "Inception (2010) - 1080p.mkv", IsDirectory = false },
            new() { FullName = "/movies/Inception (2010)/Inception (2010) - 720p.mkv", Name = "Inception (2010) - 720p.mkv", IsDirectory = false }
        };

        var result = movieResolver.ResolveMultiple(parent, files, CollectionType.movies, Mock.Of<IDirectoryService>());

        Assert.NotNull(result);
        Assert.Single(result.Items);
        Assert.All(result.Items, item => Assert.IsType<Movie>(item));
        Assert.Single(((Video)result.Items[0]).LocalAlternateVersions);
    }

    [Theory]
    [InlineData("Dune (2021)", "Dune (2021).mkv", "Dune", 2021)]
    [InlineData("The Shack (2017) [tmdbid-345938]", "shack.mkv", "The Shack", 2017)]
    [InlineData("Blade Runner 2049 (2017)", "Blade.Runner.2049.1080p.mkv", "Blade Runner 2049", 2017)]
    [InlineData("[REC] (2007)", "rec.mkv", "[REC]", 2007)]
    [InlineData("Dune (2021) {tmdb-438631}", "dune.mkv", "Dune", 2021)]
    [InlineData("Dune (2021) 1080p BluRay x264", "dune.mkv", "Dune", 2021)]
    [InlineData("Dune [2021]", "dune.mkv", "Dune", 2021)]
    [InlineData("Dune [2021)", "dune.mkv", "Dune [2021)", null)]
    [InlineData("Blade Runner (1982) Final Cut", "br.mkv", "Blade Runner Final Cut", 1982)]
    [InlineData("Blade Runner (1982)Final Cut", "br.mkv", "Blade Runner Final Cut", 1982)]
    [InlineData("Film 14", "Octopussy (1983).mkv", "Octopussy", 1983)]
    [InlineData("Blade Runner 2049", "br.mkv", "Blade Runner 2049", null)]
    [InlineData("(2012)", "film.mkv", "(2012)", null)]
    [InlineData("La Haine", "lahaine.mkv", "La Haine", null)]
    public void Resolve_FilmInItsOwnFolder_TakesTheYearOutOfTheName(string folder, string file, string name, int? year)
    {
        var movie = ResolveFolder(folder, new FileSystemMetadata { FullName = $"/movies/{folder}/{file}", Name = file });

        Assert.Equal(name, movie.Name);
        Assert.Equal(year, movie.ProductionYear);
    }

    [Fact]
    public void Resolve_FilmOfADisc_TakesTheYearOutOfTheName()
    {
        var movie = ResolveFolder("Dune (2021)", new FileSystemMetadata { FullName = "/movies/Dune (2021)/BDMV", Name = "BDMV", IsDirectory = true });

        Assert.Equal("Dune", movie.Name);
        Assert.Equal(2021, movie.ProductionYear);
    }

    private static Movie ResolveFolder(string folder, FileSystemMetadata child)
    {
        var resolver = new MovieResolver(Mock.Of<IImageProcessor>(), Mock.Of<ILogger<MovieResolver>>(), _namingOptions, Mock.Of<IDirectoryService>(), _videoListResolver);
        return Assert.IsType<Movie>(((IItemResolver)resolver).ResolvePath(new ItemResolveArgs(Mock.Of<IServerApplicationPaths>(), Mock.Of<IItemResolutionPolicy>())
        {
            LibraryOptions = new LibraryOptions(),
            Parent = new Folder { Path = "/movies" },
            CollectionType = CollectionType.movies,
            FileInfo = new FileSystemMetadata { FullName = $"/movies/{folder}", Name = folder, IsDirectory = true },
            FileSystemChildren = [child]
        }));
    }
}
