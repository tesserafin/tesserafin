using System;
using System.IO;
using System.Linq;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Api.Models.LibraryStructureDto;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Querying;
using Xunit;

namespace Tesserafin.Server.Integration.Tests;

/// <summary>
/// The list of a library holds the kinds that were asked for, or the main kinds of the library when none were.
/// </summary>
public sealed class LibraryKindsEndToEndTests(TesserafinApplicationFactory factory) : IClassFixture<TesserafinApplicationFactory>
{
    [Fact]
    public async Task ListOfAShowLibrary_HoldsOnlyTheRequestedKinds()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(client));
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = Directory.CreateTempSubdirectory("library-kinds-").FullName;
        try
        {
            var season = Directory.CreateDirectory(Path.Combine(source, "Some Show", "Season 01")).FullName;
            await File.WriteAllTextAsync(Path.Combine(season, "Some Show S01E01.mkv"), string.Empty, cancellationToken);
            var body = new AddVirtualFolderDto
            {
                LibraryOptions = new LibraryOptions
                {
                    EnableRealtimeMonitor = false,
                    PathInfos = [new MediaPathInfo(source)],
                    TypeOptions = [new TypeOptions { Type = nameof(Series) }, new TypeOptions { Type = nameof(Season) }, new TypeOptions { Type = nameof(Episode) }]
                }
            };
            using var created = await client.PostAsJsonAsync("Library/VirtualFolders?collectionType=tvshows&name=kinds", body, cancellationToken);
            created.EnsureSuccessStatusCode();
            await factory.Services.GetRequiredService<ILibraryScanCoordinator>().ScanAsync(new Progress<double>(), cancellationToken).WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
            var library = factory.Services.GetRequiredService<ILibraryStructureReader>().GetVirtualFolders().Single(folder => folder.Name == "kinds").ItemId;

            Assert.Equal(["Some Show"], await NamesAsync(string.Empty));
            Assert.Equal(["Some Show"], await NamesAsync("&includeItemTypes=Series"));
            Assert.Equal(["Season 1"], await NamesAsync("&includeItemTypes=Season"));
            Assert.Equal(["Some Show S01E01"], await NamesAsync("&includeItemTypes=Episode"));

            async Task<string?[]> NamesAsync(string kinds)
            {
                var page = await client.GetFromJsonAsync<QueryResult<BaseItemDto>>($"Items?parentId={library}&recursive=true{kinds}", JsonDefaults.Options, cancellationToken);
                return [.. page!.Items.Select(item => item.Name)];
            }
        }
        finally
        {
            Directory.Delete(source, true);
        }
    }
}
