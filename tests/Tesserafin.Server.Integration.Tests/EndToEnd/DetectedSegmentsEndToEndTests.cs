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

public sealed class DetectedSegmentsEndToEndTests(E2eApplicationFactory factory) : IClassFixture<E2eApplicationFactory>
{
    [Fact(Timeout = 240_000)]
    public async Task Find_InNewAndReplacedEpisodes_OffersIntrosAndCreditsUntilTheFileChanges()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient();
        var (token, _) = await factory.EnsureAuthenticatedAsync();
        client.DefaultRequestHeaders.AddAuthHeader(token);
        var scans = factory.Services.GetRequiredService<ILibraryScanCoordinator>();
        var catalogue = factory.Services.GetRequiredService<IItemRepository>();
        var finder = factory.Services.GetRequiredService<ISegmentFinder>();
        var cache = Path.Combine(factory.Services.GetRequiredService<IApplicationPaths>().CachePath, "segments");

        var directory = Directory.CreateTempSubdirectory("detected-intro-").FullName;
        try
        {
            var television = Directory.CreateDirectory(Path.Combine(directory, "TV")).FullName;
            var season = Directory.CreateDirectory(Path.Combine(television, "Theme Series", "Season 01")).FullName;
            string PathOf(int episode) => Path.Combine(season, $"Theme Series S01E0{episode}.mkv");

            // The second has a scene after the credits. The fourth has no intro and no credits. The fifth is not a film, and the sixth is away: they stop nothing.
            var coldOpens = new[] { 0, 12, 31 };
            var lastScenes = new[] { 0, 14, 0 };
            for (var i = 0; i < coldOpens.Length; i++)
            {
                await EndToEndMediaFixtures.CreateEpisodeAsync(PathOf(i + 1), i + 1, coldOpens[i], introSeconds: 25, creditsSeconds: 40, lastSceneSeconds: lastScenes[i]);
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
                Assert.Equal(MediaSegmentOrigin.Detected, intro.Origin);
                Assert.InRange(TimeSpan.FromTicks(intro.StartTicks).TotalSeconds, coldOpens[i] - 0.5, coldOpens[i] + 1);
                Assert.InRange(TimeSpan.FromTicks(intro.EndTicks).TotalSeconds, coldOpens[i] + 23.5, coldOpens[i] + 25.25);

                var credits = Assert.Single(await SegmentsOf(i + 1, MediaSegmentType.Outro));
                var end = EndToEndMediaFixtures.EpisodeSeconds - lastScenes[i];
                Assert.Equal(MediaSegmentOrigin.Detected, credits.Origin);
                Assert.InRange(TimeSpan.FromTicks(credits.StartTicks).TotalSeconds, end - 40.5, end - 39);
                if (lastScenes[i] == 0)
                {
                    // Nothing is left, so a player offers the next episode.
                    Assert.Equal(EpisodeOf(i + 1).RunTimeTicks, credits.EndTicks);
                }
                else
                {
                    Assert.InRange(TimeSpan.FromTicks(credits.EndTicks).TotalSeconds, end - 2, end);
                }
            }

            foreach (var episode in new[] { 4, 5 })
            {
                Assert.Empty(await IntrosOf(episode));
                Assert.Empty(await SegmentsOf(episode, MediaSegmentType.Outro));
            }

            // What is away is tried again. Nothing else is read a second time.
            Assert.Equal(2 * 5, Directory.GetFiles(cache).Length);
            File.Move(PathOf(6) + ".away", PathOf(6));
            await finder.FindAsync(new Progress<double>(), cancellationToken);
            Assert.Single(await IntrosOf(6));
            var kept = Directory.GetFiles(cache);
            Assert.Equal(2 * 6, kept.Length);
            var written = kept.Select(File.GetLastWriteTimeUtc).ToArray();
            await finder.FindAsync(new Progress<double>(), cancellationToken);
            Assert.Equal(written, kept.Select(File.GetLastWriteTimeUtc));

            // "No intro" is not found again.
            var third = EpisodeOf(3).Id;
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

            BaseItem EpisodeOf(int episode) => Assert.Single(catalogue.GetItemList(new InternalItemsQuery { Path = PathOf(episode) }));

            Task<IReadOnlyList<MediaSegmentDto>> IntrosOf(int episode) => SegmentsOf(episode, MediaSegmentType.Intro);

            async Task<IReadOnlyList<MediaSegmentDto>> SegmentsOf(int episode, MediaSegmentType type)
            {
                var result = await client.GetFromJsonAsync<QueryResult<MediaSegmentDto>>($"MediaSegments/{EpisodeOf(episode).Id}?includeSegmentTypes={type}", JsonDefaults.Options, cancellationToken);
                return result!.Items;
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
