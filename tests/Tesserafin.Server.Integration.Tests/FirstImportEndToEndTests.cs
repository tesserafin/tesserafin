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
    public async Task AFilmReportedByRadarr_AppearsInALibraryThatWasEmpty_AndLeavesIt()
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
                        PathInfos = [new MediaPathInfo(source)],
                        UseOnlineSources = false
                    }
                },
                cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
            await factory.Services.GetRequiredService<ILibraryScanCoordinator>().ScanAsync(new Progress<double>(), cancellationToken);

            var folder = Directory.CreateDirectory(Path.Combine(source, "First Import (2026)")).FullName;
            var film = await EndToEndMediaFixtures.CreateH264AacMp4Async(folder, "First Import (2026).mp4", durationSeconds: 1);

            // The start of what Radarr sends to a webhook. It names the folder as it sees it in its own container.
            await ReportAsync("Library/Media/Webhook", """{"movie":{"id":1,"title":"First Import","year":2026,"folderPath":"/movies/First Import (2026)","tags":[]},"isUpgrade":false,"eventType":"Download","instanceName":"Radarr"}""");
            await WaitForAsync(1, "The film never appeared.");

            // Word for word what Radarr 7.1 sends through its "Emby / Jellyfin" connection. Another film stays: a folder
            // with nothing left in it is taken for a drive that is not there.
            await EndToEndMediaFixtures.CreateH264AacMp4Async(source, "Another Film (2025).mp4", durationSeconds: 1);
            Directory.Delete(folder, true);
            await ReportAsync("Library/Media/Updated", $$"""{"updates":[{"path":{{JsonSerializer.Serialize(folder)}},"updateType":"Deleted"}]}""");
            await WaitForAsync(0, "The film never went away.");

            async Task ReportAsync(string address, string report)
            {
                using var content = new StringContent(report, Encoding.UTF8, "application/json");
                using var reported = await client.PostAsync(address, content, cancellationToken);
                Assert.Equal(HttpStatusCode.NoContent, reported.StatusCode);
            }

            async Task WaitForAsync(int count, string failure)
            {
                var deadline = DateTime.UtcNow.AddSeconds(30);
                while (catalogue.GetItemList(new InternalItemsQuery { Path = film }).Count != count)
                {
                    Assert.True(DateTime.UtcNow < deadline, failure);
                    await Task.Delay(200, cancellationToken);
                }
            }
        }
        finally
        {
            Directory.Delete(source, true);
        }
    }
}
