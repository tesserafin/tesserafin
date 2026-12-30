using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Api.Models.LibraryStructureDto;
using Tesserafin.Api.Models.MediaSegmentDtos;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.MediaSegments;
using Tesserafin.Controller.Persistence;
using Tesserafin.Data.Enums;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.MediaSegments;
using Tesserafin.Model.Querying;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.EndToEnd;

public sealed class DetectedIntroEndToEndTests(E2eApplicationFactory factory) : IClassFixture<E2eApplicationFactory>
{
    [Fact(Timeout = 240_000)]
    public async Task FindIntros_InNewAndReplacedEpisodes_OffersThemUntilTheFileChanges()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient();
        var (token, _) = await factory.EnsureAuthenticatedAsync();
        client.DefaultRequestHeaders.AddAuthHeader(token);
        var scans = factory.Services.GetRequiredService<ILibraryScanCoordinator>();
        var catalogue = factory.Services.GetRequiredService<IItemRepository>();
        var finder = factory.Services.GetRequiredService<IIntroFinder>();
        var cache = Path.Combine(factory.Services.GetRequiredService<IApplicationPaths>().CachePath, "intros");

        var directory = Directory.CreateTempSubdirectory("detected-intro-").FullName;
        try
        {
            var television = Directory.CreateDirectory(Path.Combine(directory, "TV")).FullName;
            var season = Directory.CreateDirectory(Path.Combine(television, "Theme Series", "Season 01")).FullName;
            string PathOf(int episode) => Path.Combine(season, $"Theme Series S01E0{episode}.mkv");

            // The fourth has no intro. The fifth is not a film, and the sixth is away: they stop nothing.
            var coldOpens = new[] { 0, 12, 31 };
            for (var i = 0; i < coldOpens.Length; i++)
            {
                await EndToEndMediaFixtures.CreateEpisodeAsync(PathOf(i + 1), i + 1, coldOpens[i], introSeconds: 25);
            }

            await EndToEndMediaFixtures.CreateEpisodeAsync(PathOf(4), 4, 20, introSeconds: 0);
            var body = new AddVirtualFolderDto
            {
                LibraryOptions = new LibraryOptions { PathInfos = [new MediaPathInfo(television)], UseOnlineSources = false },
            };
            await EndToEndMediaFixtures.CreateEpisodeAsync(PathOf(5), 5, 20, introSeconds: 25);
            File.Copy(PathOf(5), PathOf(6));
            using var added = await client.PostAsJsonAsync("Library/VirtualFolders?collectionType=tvshows&refreshLibrary=false&name=Themes", body, JsonDefaults.Options, cancellationToken);
            added.EnsureSuccessStatusCode();
            await scans.ScanAsync(new Progress<double>(), cancellationToken);
            Assert.Empty(await IntrosOf(1));

            await File.WriteAllTextAsync(PathOf(5), "not a film", cancellationToken);
            File.Move(PathOf(6), PathOf(6) + ".away");
            await finder.FindAsync(new Progress<double>(), cancellationToken);
            for (var i = 0; i < coldOpens.Length; i++)
            {
                var intro = Assert.Single(await IntrosOf(i + 1));
                Assert.Equal(MediaSegmentType.Intro, intro.Type);
                Assert.Equal(MediaSegmentOrigin.Detected, intro.Origin);
                Assert.InRange(TimeSpan.FromTicks(intro.StartTicks).TotalSeconds, coldOpens[i] - 0.5, coldOpens[i] + 1);
                Assert.InRange(TimeSpan.FromTicks(intro.EndTicks).TotalSeconds, coldOpens[i] + 23.5, coldOpens[i] + 25.25);
            }

            Assert.Empty(await IntrosOf(4));

            Assert.Empty(await IntrosOf(5));

            // What is away is tried again. Nothing else is read a second time.
            Assert.Equal(5, Directory.GetFiles(cache).Length);
            File.Move(PathOf(6) + ".away", PathOf(6));
            await finder.FindAsync(new Progress<double>(), cancellationToken);
            Assert.Single(await IntrosOf(6));
            var kept = Directory.GetFiles(cache);
            Assert.Equal(6, kept.Length);
            var written = kept.Select(File.GetLastWriteTimeUtc).ToArray();
            await finder.FindAsync(new Progress<double>(), cancellationToken);
            Assert.Equal(written, kept.Select(File.GetLastWriteTimeUtc));

            // "No intro" is not found again.
            var third = Assert.Single(catalogue.GetItemList(new InternalItemsQuery { Path = PathOf(3) })).Id;
            using var refused = await client.PutAsJsonAsync($"MediaSegments/{third}/Intro", new SegmentTimesDto { StartTicks = 0, EndTicks = 0 }, JsonDefaults.Options, cancellationToken);
            refused.EnsureSuccessStatusCode();

            // A new file for an episode is another timeline, and the others don't move.
            await EndToEndMediaFixtures.CreateEpisodeAsync(PathOf(1), 9, 40, introSeconds: 25);
            File.SetLastWriteTimeUtc(PathOf(1), DateTime.UtcNow.AddSeconds(2));
            await scans.ScanAsync(new Progress<double>(), cancellationToken);
            Assert.Empty(await IntrosOf(1));
            await finder.FindAsync(new Progress<double>(), cancellationToken);
            Assert.InRange(TimeSpan.FromTicks(Assert.Single(await IntrosOf(1)).StartTicks).TotalSeconds, 39.5, 41);
            Assert.InRange(TimeSpan.FromTicks(Assert.Single(await IntrosOf(2)).StartTicks).TotalSeconds, 11.5, 13);
            Assert.Empty(await IntrosOf(3));

            async Task<IReadOnlyList<MediaSegmentDto>> IntrosOf(int episode)
            {
                var item = Assert.Single(catalogue.GetItemList(new InternalItemsQuery { Path = PathOf(episode) }));
                var result = await client.GetFromJsonAsync<QueryResult<MediaSegmentDto>>($"MediaSegments/{item.Id}", JsonDefaults.Options, cancellationToken);
                return result!.Items;
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
