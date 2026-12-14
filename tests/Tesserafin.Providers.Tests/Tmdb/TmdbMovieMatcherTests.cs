using System;
using Tesserafin.Providers.Plugins.Tmdb.Movies;
using TMDbLib.Objects.Search;
using Xunit;

namespace Tesserafin.Providers.Tests.Tmdb;

public static class TmdbMovieMatcherTests
{
    private static readonly SearchMovie _paprikas = Result(1, "Youp van 't Hek: Prachtige Paprika's", null, 2005);
    private static readonly SearchMovie _paprika1991 = Result(2, "Paprika", null, 1991);
    private static readonly SearchMovie _paprika2006 = Result(3, "Paprika", "\u30d1\u30d7\u30ea\u30ab", 2006);

    [Fact]
    public static void FindByTitle_OnlyPartialMatch_ReturnsNull()
        => Assert.Null(TmdbMovieMatcher.FindByTitle([_paprikas], "Paprika", 0));

    [Fact]
    public static void FindByTitle_ExactMatchIsNotFirst_ReturnsExactMatch()
        => Assert.Same(_paprika1991, TmdbMovieMatcher.FindByTitle([_paprikas, _paprika1991], "paprika", 0));

    [Theory]
    [InlineData("Adam a travers le temps")]
    [InlineData("The Adam Project")]
    public static void FindByTitle_LocalizedOrOriginalTitle_IgnoresAccents(string name)
    {
        var movie = Result(4, "Adam \u00e0 travers le temps", "The Adam Project", 2022);

        Assert.Same(movie, TmdbMovieMatcher.FindByTitle([movie], name, 2022));
    }

    [Theory]
    [InlineData(2006, 3)]
    [InlineData(1991, 2)]
    [InlineData(0, 2)]
    public static void FindByTitle_OriginalAndRemake_PrefersTheClosestYear(int year, int expectedId)
        => Assert.Equal(expectedId, TmdbMovieMatcher.FindByTitle([_paprika1991, _paprika2006], "Paprika", year)?.Id);

    [Fact]
    public static void FindByTitle_YearOffByOne_KeepsTmdbOrder()
    {
        var crash = Result(5, "Collision", "Crash", 2005);
        var namesake = Result(6, "Crash", null, 2004);

        Assert.Same(crash, TmdbMovieMatcher.FindByTitle([crash, namesake], "Crash", 2004));
    }

    [Fact]
    public static void FindByTitleNearYear_YearOffByOne_SkipsDistantYears()
        => Assert.Same(_paprika2006, TmdbMovieMatcher.FindByTitleNearYear([_paprika1991, _paprika2006], "Paprika", 2005));

    [Fact]
    public static void FindByTitleNearYear_OnlyDistantYears_ReturnsNull()
        => Assert.Null(TmdbMovieMatcher.FindByTitleNearYear([_paprika1991], "Paprika", 2005));

    private static SearchMovie Result(int id, string title, string? originalTitle, int year)
        => new() { Id = id, Title = title, OriginalTitle = originalTitle ?? title, ReleaseDate = new DateTime(year, 6, 1) };
}
