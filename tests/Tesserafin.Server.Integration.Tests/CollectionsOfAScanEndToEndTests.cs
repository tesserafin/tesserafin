using System;
using System.IO;
using System.Linq;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Api.Models.LibraryStructureDto;
using Tesserafin.Controller.Library;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Querying;
using Tesserafin.Model.Tasks;
using Xunit;

namespace Tesserafin.Server.Integration.Tests;

/// <summary>
/// The first scan of a server makes the collection of a saga, and with it the library that holds the
/// collections. That library is a change of the libraries, which waits for the scans to be over.
/// </summary>
public sealed class CollectionsOfAScanEndToEndTests(TesserafinApplicationFactory factory) : IClassFixture<TesserafinApplicationFactory>
{
    [Fact]
    public async Task ScanInsideAnotherOne_IsRefused_InPlaceOfWaitingForItself()
    {
        var scans = factory.Services.GetRequiredService<ILibraryScanCoordinator>();
        var cancellationToken = TestContext.Current.CancellationToken;
        Task? inner = null;
        await scans.ApplyLibraryChangeAsync(() => inner = scans.ScanAsync(new Progress<double>(), cancellationToken), true, false, cancellationToken);
        await Assert.ThrowsAsync<InvalidOperationException>(() => inner!);
    }

    [Fact(Timeout = 180_000)]
    public async Task FirstScan_MakesTheCollectionOfASaga_AndEnds()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(client));
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = Directory.CreateTempSubdirectory("saga-").FullName;
        try
        {
            foreach (var (name, year) in new[] { ("The Chase", 2014), ("Another Chase", 2017) })
            {
                var folder = Directory.CreateDirectory(Path.Combine(source, $"{name} ({year})")).FullName;
                await File.WriteAllTextAsync(Path.Combine(folder, $"{name} ({year}).mkv"), string.Empty, cancellationToken);
                await File.WriteAllTextAsync(
                    Path.Combine(folder, "movie.nfo"),
                    $"<movie><title>{name}</title><year>{year}</year><set><name>Chase Collection</name></set></movie>",
                    cancellationToken);
            }

            var body = new AddVirtualFolderDto
            {
                LibraryOptions = new LibraryOptions
                {
                    PathInfos = [new MediaPathInfo(source)],
                    UseOnlineSources = false
                }
            };
            using var created = await client.PostAsJsonAsync("Library/VirtualFolders?collectionType=movies&name=saga", body, cancellationToken);
            created.EnsureSuccessStatusCode();
            var start = DateTime.UtcNow;
            await factory.Services.GetRequiredService<ILibraryScanCoordinator>().ScanAsync(new Progress<double>(), cancellationToken).WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);

            // It asks for another scan, which reads the new library and changes nothing else.
            var task = factory.Services.GetRequiredService<ITaskManager>().ScheduledTasks.Single(worker => worker.ScheduledTask.Key == "RefreshLibrary");
            for (var i = 0; i < 300 && (task.State != TaskState.Idle || !(task.LastExecutionResult?.StartTimeUtc >= start)); i++)
            {
                await Task.Delay(200, cancellationToken);
            }

            Assert.InRange(task.LastExecutionResult!.StartTimeUtc, start, DateTime.UtcNow);
            Assert.Equal(TaskCompletionStatus.Completed, task.LastExecutionResult.Status);
            var collection = Assert.Single(await ItemsAsync("includeItemTypes=BoxSet"));
            Assert.Equal("Chase Collection", collection.Name);
            Assert.Equal(["Another Chase", "The Chase"], (await ItemsAsync($"parentId={collection.Id}")).Select(film => film.Name).Order());
        }
        finally
        {
            Directory.Delete(source, true);
        }

        async Task<BaseItemDto[]> ItemsAsync(string query)
        {
            var page = await client.GetFromJsonAsync<QueryResult<BaseItemDto>>($"Items?recursive=true&{query}", JsonDefaults.Options, cancellationToken);
            return [.. page!.Items];
        }
    }
}
