using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Api.Models.LibraryStructureDto;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Persistence;
using Tesserafin.Model.Configuration;
using Tesserafin.Server.Integration.Tests.EndToEnd;
using Xunit;

namespace Tesserafin.Server.Integration.Tests;

/// <summary>
/// A library that is empty when it is made, as it is for someone who starts with Radarr, gets its first film.
/// </summary>
public sealed class FirstImportEndToEndTests(TesserafinApplicationFactory factory) : IClassFixture<TesserafinApplicationFactory>
{
    [Fact]
    public async Task AFilmReportedByRadarr_AppearsInALibraryThatWasEmpty()
    {
        using var client = factory.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;
        client.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(client));
        factory.Services.GetRequiredService<IServerConfigurationManager>().Configuration.LibraryMonitorDelay = 1;
        var catalogue = factory.Services.GetRequiredService<IItemRepository>();
        var source = Directory.CreateTempSubdirectory("first-import-").FullName;
        try
        {
            using var created = await client.PostAsJsonAsync(
                "Library/VirtualFolders?collectionType=movies&name=first-import",
                new AddVirtualFolderDto
                {
                    LibraryOptions = new LibraryOptions
                    {
                        EnableRealtimeMonitor = false,
                        PathInfos = [new MediaPathInfo(source)],
                        TypeOptions = [new TypeOptions { Type = nameof(Movie) }]
                    }
                },
                cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
            await factory.Services.GetRequiredService<ILibraryScanCoordinator>().ScanAsync(new Progress<double>(), cancellationToken);

            var folder = Directory.CreateDirectory(Path.Combine(source, "First Import (2026)")).FullName;
            var film = await EndToEndMediaFixtures.CreateH264AacMp4Async(folder, "First Import (2026).mp4", durationSeconds: 1);

            // Word for word what Radarr 7.1 sends through its "Emby / Jellyfin" connection.
            using var content = new StringContent($$"""{"updates":[{"path":{{JsonSerializer.Serialize(folder)}},"updateType":"Created"}]}""", Encoding.UTF8, "application/json");
            using var reported = await client.PostAsync("Library/Media/Updated", content, cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, reported.StatusCode);

            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (catalogue.GetItemList(new InternalItemsQuery { Path = film }).Count == 0)
            {
                Assert.True(DateTime.UtcNow < deadline, "The film never appeared.");
                await Task.Delay(200, cancellationToken);
            }
        }
        finally
        {
            Directory.Delete(source, true);
        }
    }
}
