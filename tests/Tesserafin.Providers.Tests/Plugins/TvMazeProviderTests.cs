using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.Entities;
using Tesserafin.Providers.Plugins.TvMaze;
using Xunit;

namespace Tesserafin.Providers.Tests.Plugins;

public class TvMazeProviderTests
{
    private const string Lost = """
        {"id":123,"name":"Lost","premiered":"2004-09-22","externals":{"imdb":"tt0411008","thetvdb":73739},"summary":"<p>unused</p>"}
        """;

    [Theory]
    [InlineData("tt0411008")]
    [InlineData("https://www.imdb.com/title/tt0411008/?ref_=fn")]
    public async Task Search_ResolvesImdbReferenceInTitleField(string query)
    {
        using var handler = new RecordingHandler(Lost);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var client = CreateClient(handler, cache);
        var provider = new TvMazeSeriesProvider(client);

        var result = Assert.Single(await provider.GetSearchResults(new SeriesInfo { Name = query }, CancellationToken.None));

        Assert.Equal("Lost", result.Name);
        Assert.Equal(2004, result.ProductionYear);
        Assert.Equal("123", result.GetProviderId(MetadataProvider.TvMaze));
        Assert.Equal("tt0411008", result.GetProviderId(MetadataProvider.Imdb));
        Assert.Equal("73739", result.GetProviderId(MetadataProvider.Tvdb));
        Assert.Null(result.ImageUrl);
        Assert.Null(result.Overview);
        Assert.Equal("https://api.tvmaze.com/lookup/shows?imdb=tt0411008", Assert.Single(handler.Requests).AbsoluteUri);
    }

    [Fact]
    public async Task Search_MissingExplicitIdNeverFallsBackToTitle()
    {
        using var handler = new RecordingHandler(statusCode: HttpStatusCode.NotFound);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var client = CreateClient(handler, cache);
        var provider = new TvMazeSeriesProvider(client);
        var info = new SeriesInfo { Name = "Lost" };
        info.SetProviderId(MetadataProvider.Imdb, "tt0411008");

        Assert.Empty(await provider.GetSearchResults(info, CancellationToken.None));
        Assert.False((await provider.GetMetadata(info, CancellationToken.None)).HasMetadata);
        Assert.Equal("?imdb=tt0411008", Assert.Single(handler.Requests).Query);
    }

    [Fact]
    public async Task Search_WithYearKeepsCandidates_AutomaticMatchRequiresUniqueTitleAndYear()
    {
        const string Catalog = """
            [
              {"show":{"id":2,"name":"Les Revenants","premiered":"2015-03-09"}},
              {"show":{"id":1,"name":"Les Revenants","premiered":"2012-11-26"}},
              {"show":{"id":3,"name":"Les Revenants revisités","premiered":"2012-01-01"}}
            ]
            """;
        using var handler = new RecordingHandler(Catalog);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var client = CreateClient(handler, cache);
        var provider = new TvMazeSeriesProvider(client);
        var query = new SeriesInfo { Name = "Les Revenants", Year = 2012 };

        var search = (await provider.GetSearchResults(query, CancellationToken.None)).ToArray();
        Assert.Equal(3, search.Length);
        Assert.Equal("1", search[0].GetProviderId(MetadataProvider.TvMaze));
        var result = await provider.GetMetadata(query, CancellationToken.None);
        Assert.True(result.HasMetadata);
        Assert.Equal("1", result.Item.GetProviderId(MetadataProvider.TvMaze));

        query.Year = null;
        Assert.False((await provider.GetMetadata(query, CancellationToken.None)).HasMetadata);
        query.Year = 1995;
        Assert.False((await provider.GetMetadata(query, CancellationToken.None)).HasMetadata);
        Assert.Equal("?q=Les%20Revenants", Assert.Single(handler.Requests).Query);
    }

    [Fact]
    public async Task Series_RejectsConflictWithExistingCatalogueId()
    {
        using var handler = new RecordingHandler(Lost);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var client = CreateClient(handler, cache);
        var provider = new TvMazeSeriesProvider(client);
        var info = new SeriesInfo { Name = "Lost" };
        info.SetProviderId(MetadataProvider.TvMaze, "123");
        info.SetProviderId(MetadataProvider.Imdb, "tt9999999");

        Assert.False((await provider.GetMetadata(info, CancellationToken.None)).HasMetadata);
        Assert.Empty(await provider.GetSearchResults(info, CancellationToken.None));
        Assert.Equal("/shows/123", Assert.Single(handler.Requests).AbsolutePath);
    }

    [Fact]
    public async Task Search_RejectsUnrelatedUrlsAndSkipsUnmappedTmdbIdDuringScan()
    {
        using var handler = new RecordingHandler();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var client = CreateClient(handler, cache);
        var provider = new TvMazeSeriesProvider(client);

        Assert.Empty(await provider.GetSearchResults(new SeriesInfo { Name = "https://example.com/title/tt0411008/" }, CancellationToken.None));
        var info = new SeriesInfo { Name = "Lost" };
        info.SetProviderId(MetadataProvider.Tmdb, "4607");
        Assert.False((await provider.GetMetadata(info, CancellationToken.None)).HasMetadata);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Episodes_ShareAiringCatalogueOnlyForUnambiguousNumberedMatches()
    {
        const string Episodes = """
            [
              {"id":10,"name":"First","type":"regular","season":1,"number":1,"airdate":"2004-09-22"},
              {"id":11,"name":"Second","type":"regular","season":1,"number":2},
              {"id":12,"name":"Extra","type":"significant_special","season":1,"number":2},
              {"id":13,"name":"Duplicate one","type":"regular","season":1,"number":3},
              {"id":14,"name":"Duplicate two","type":"regular","season":1,"number":3}
            ]
            """;
        using var handler = new RecordingHandler(Episodes);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var client = CreateClient(handler, cache);
        var provider = new TvMazeEpisodeProvider(client);

        var results = await Task.WhenAll(
            provider.GetMetadata(EpisodeLookup(1), CancellationToken.None),
            provider.GetMetadata(EpisodeLookup(2), CancellationToken.None));

        Assert.All(results, result => Assert.True(result.HasMetadata));
        Assert.Equal("First", results[0].Item.Name);
        Assert.Equal(new DateTime(2004, 9, 22, 0, 0, 0, DateTimeKind.Utc), results[0].Item.PremiereDate);
        Assert.Equal("Second", results[1].Item.Name);
        Assert.Equal("11", results[1].Item.GetProviderId(MetadataProvider.TvMaze));
        Assert.False((await provider.GetMetadata(EpisodeLookup(3), CancellationToken.None)).HasMetadata);
        Assert.False((await provider.GetMetadata(EpisodeLookup(4), CancellationToken.None)).HasMetadata);
        var existing = EpisodeLookup(2);
        existing.SetProviderId(MetadataProvider.TvMaze, "999");
        Assert.False((await provider.GetMetadata(existing, CancellationToken.None)).HasMetadata);
        Assert.Equal("/shows/123/episodes", Assert.Single(handler.Requests).AbsolutePath);
    }

    [Fact]
    public async Task Episodes_SkipMissingNumbersSpecialsMultiEpisodeAndAlternateOrdersWithoutNetwork()
    {
        using var handler = new RecordingHandler();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var client = CreateClient(handler, cache);
        var provider = new TvMazeEpisodeProvider(client);

        var special = EpisodeLookup(1);
        special.ParentIndexNumber = 0;
        var unnumbered = EpisodeLookup(1);
        unnumbered.IndexNumber = null;
        var multi = EpisodeLookup(1);
        multi.IndexNumberEnd = 2;
        var dvd = EpisodeLookup(1);
        dvd.SeriesDisplayOrder = "dvd";
        var missing = EpisodeLookup(1);
        missing.IsMissingEpisode = true;

        foreach (var info in new[] { special, unnumbered, multi, dvd, missing })
        {
            Assert.False((await provider.GetMetadata(info, CancellationToken.None)).HasMetadata);
        }

        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, 1)]
    [InlineData(HttpStatusCode.ServiceUnavailable, 2)]
    public async Task Unavailable_IsNotAnEmptyMatchAndRateLimitPreventsNewRequests(HttpStatusCode status, int requestCount)
    {
        using var handler = new RecordingHandler(statusCode: status);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var client = CreateClient(handler, cache);
        var provider = new TvMazeSeriesProvider(client);

        foreach (var name in new[] { "Lost", "Firefly" })
        {
            var ex = await Assert.ThrowsAsync<HttpRequestException>(
                () => provider.GetSearchResults(new SeriesInfo { Name = name }, CancellationToken.None));
            Assert.Equal(status, ex.StatusCode);
        }

        Assert.Equal(requestCount, handler.Requests.Count);
    }

    [Fact]
    public void Attribution_LinksToTheProviderSpecificItem()
    {
        var provider = new TvMazeExternalReferences();
        var series = new Series();
        var episode = new Episode();
        series.SetProviderId(MetadataProvider.TvMaze, "123");
        episode.SetProviderId(MetadataProvider.TvMaze, "10");
        Assert.Equal("https://www.tvmaze.com/shows/123", Assert.Single(provider.GetExternalUrls(series)));
        Assert.Equal("https://www.tvmaze.com/episodes/10", Assert.Single(provider.GetExternalUrls(episode)));
    }

    [Fact]
    public async Task Poster_IsGivenToASeriesThatTvMazeIdentified()
    {
        using var handler = new RecordingHandler("""
            {"id":123,"name":"Lost","image":{"medium":"https://static.tvmaze.com/uploads/images/medium_portrait/0/1.jpg","original":"https://static.tvmaze.com/uploads/images/original_untouched/0/1.jpg"}}
            """);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var client = CreateClient(handler, cache);
        var series = new Series();
        series.SetProviderId(MetadataProvider.TvMaze, "123");

        var image = Assert.Single(await new TvMazeImageProvider(client).GetImages(series, CancellationToken.None));

        Assert.Equal(ImageType.Primary, image.Type);
        Assert.Equal("https://static.tvmaze.com/uploads/images/original_untouched/0/1.jpg", image.Url);
        Assert.Equal("https://static.tvmaze.com/uploads/images/medium_portrait/0/1.jpg", image.ThumbnailUrl);
        Assert.Equal("https://api.tvmaze.com/shows/123", Assert.Single(handler.Requests).AbsoluteUri);
    }

    [Fact]
    public async Task Poster_IsNotAskedForASeriesThatTvMazeDidNotIdentify()
    {
        using var handler = new RecordingHandler(Lost);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var client = CreateClient(handler, cache);
        var series = new Series { Name = "Lost" };
        series.SetProviderId(MetadataProvider.Imdb, "tt0411008");

        Assert.Empty(await new TvMazeImageProvider(client).GetImages(series, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"medium":null,"original":null}""")]
    [InlineData("""{"original":"http://static.tvmaze.com/1.jpg"}""")]
    [InlineData("""{"original":"https://192.168.1.1/1.jpg"}""")]
    public async Task Poster_ComesFromTheImagesOfTvMazeOnly(string image)
    {
        using var handler = new RecordingHandler($$"""{"id":123,"name":"Lost","image":{{image}}}""");
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var client = CreateClient(handler, cache);
        var series = new Series();
        series.SetProviderId(MetadataProvider.TvMaze, "123");

        Assert.Empty(await new TvMazeImageProvider(client).GetImages(series, CancellationToken.None));
    }

    private static EpisodeInfo EpisodeLookup(int number)
        => new() { ParentIndexNumber = 1, IndexNumber = number, SeriesProviderIds = { [nameof(MetadataProvider.TvMaze)] = "123" } };

    private static TvMazeClient CreateClient(RecordingHandler handler, IMemoryCache cache)
    {
        var factory = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(handler, disposeHandler: false));
        return new TvMazeClient(factory.Object, cache, TimeProvider.System);
    }
}
