using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Tesserafin.Api.Models.LibraryDtos;
using Tesserafin.Extensions.Json;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.Controllers;

public sealed class LibraryControllerTests : IClassFixture<TesserafinApplicationFactory>
{
    private readonly TesserafinApplicationFactory _factory;
    private static string? _accessToken;

    public LibraryControllerTests(TesserafinApplicationFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("Items/{0}/File")]
    [InlineData("Items/{0}/ThemeSongs")]
    [InlineData("Items/{0}/ThemeVideos")]
    [InlineData("Items/{0}/ThemeMedia")]
    [InlineData("Items/{0}/Ancestors")]
    [InlineData("Items/{0}/Download")]
    [InlineData("Items/{0}/Collections")]
    [InlineData("Artists/{0}/Similar")]
    [InlineData("Items/{0}/Similar")]
    [InlineData("Albums/{0}/Similar")]
    [InlineData("Shows/{0}/Similar")]
    [InlineData("Movies/{0}/Similar")]
    [InlineData("Trailers/{0}/Similar")]
    public async Task Get_NonexistentItemId_NotFound(string format)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.AddAuthHeader(_accessToken ??= await AuthHelper.CompleteStartupAsync(client));

        var response = await client.GetAsync(string.Format(CultureInfo.InvariantCulture, format, Guid.NewGuid()), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("Items/{0}")]
    [InlineData("Items?ids={0}")]
    public async Task Delete_NonexistentItemId_Unauthorised(string format)
    {
        var client = _factory.CreateClient();

        var response = await client.DeleteAsync(string.Format(CultureInfo.InvariantCulture, format, Guid.NewGuid()), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("Items/{0}")]
    [InlineData("Items?ids={0}")]
    public async Task Delete_NonexistentItemId_NotFound(string format)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.AddAuthHeader(_accessToken ??= await AuthHelper.CompleteStartupAsync(client));

        var response = await client.DeleteAsync(string.Format(CultureInfo.InvariantCulture, format, Guid.NewGuid()), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// A new library of series has its posters, and its titles when no key was given.
    /// </summary>
    /// <param name="type">A type of item of the library.</param>
    /// <param name="titles">The sources of titles that are on.</param>
    /// <param name="posters">The sources of images that are on.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData("Series", "TheMovieDb,TVmaze", "TheMovieDb,TVmaze")]
    [InlineData("Season", "TheMovieDb", "TheMovieDb")]
    [InlineData("Episode", "TheMovieDb,TVmaze", "Screen Grabber,TheMovieDb")]
    public async Task ANewLibraryOfSeries_UsesTheSourcesThatComeWithTheServer(string type, string titles, string posters)
    {
        var options = await GetOptionsAsync("tvshows", true);

        var sources = options.TypeOptions.Single(i => i.Type == type);
        Assert.Equal(titles, OnByDefault(sources.MetadataFetchers));
        Assert.Equal(posters, OnByDefault(sources.ImageFetchers));
    }

    [Fact]
    public async Task AnExistingLibraryOfSeries_KeepsTVmazeOff()
    {
        var options = await GetOptionsAsync("tvshows", false);

        Assert.DoesNotContain("TVmaze", OnByDefault(options.TypeOptions.Single(i => i.Type == "Series").MetadataFetchers), StringComparison.Ordinal);
    }

    private static string OnByDefault(IReadOnlyList<LibraryOptionInfoDto> sources)
        => string.Join(',', sources.Where(i => i.DefaultEnabled).Select(i => i.Name).Order(StringComparer.OrdinalIgnoreCase));

    private async Task<LibraryOptionsResultDto> GetOptionsAsync(string contentType, bool isNew)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.AddAuthHeader(_accessToken ??= await AuthHelper.CompleteStartupAsync(client));

        var options = await client.GetFromJsonAsync<LibraryOptionsResultDto>($"Libraries/AvailableOptions?libraryContentType={contentType}&isNewLibrary={isNew}", JsonDefaults.Options, TestContext.Current.CancellationToken);
        Assert.NotNull(options);
        return options;
    }
}
