using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Api.Models.LibraryStructureDto;
using Tesserafin.Api.Models.MediaSegmentDtos;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Persistence;
using Tesserafin.Data.Enums;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.MediaSegments;
using Tesserafin.Model.Querying;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.EndToEnd;

public sealed class ChapterSegmentsEndToEndTests(E2eApplicationFactory factory) : IClassFixture<E2eApplicationFactory>
{
    [Fact(Timeout = 180_000)]
    public async Task ScanAndReadSegments_UsesEachEpisodesOwnBoundaries()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient();
        var (token, _) = await factory.EnsureAuthenticatedAsync();
        client.DefaultRequestHeaders.AddAuthHeader(token);
        var scans = factory.Services.GetRequiredService<ILibraryScanCoordinator>();
        var catalogue = factory.Services.GetRequiredService<IItemRepository>();
        var sources = factory.Services.GetRequiredService<IMediaSourceManager>();

        var directory = Directory.CreateTempSubdirectory("chapter-intro-").FullName;
        try
        {
            var source = await EndToEndMediaFixtures.CreateH264AacMp4Async(directory, durationSeconds: 9);
            var television = Directory.CreateDirectory(Path.Combine(directory, "TV")).FullName;
            var season = Directory.CreateDirectory(Path.Combine(television, "Chapter Series", "Season 01")).FullName;

            var episodes = new[]
            {
                (File: "Chapter Series S01E01.mkv", Label: "Intro", Start: 0, End: 4_000, Credits: 0),
                (File: "Chapter Series S01E02.mkv", Label: "Intro", Start: 1_000, End: 6_000, Credits: 7_000),
                (File: "Chapter Series S01E03.mkv", Label: "Prologue", Start: 0, End: 4_000, Credits: 0),
            };

            foreach (var episode in episodes)
            {
                var coldOpen = episode.Start == 0 ? string.Empty : Chapter("Cold open", 0, episode.Start);
                var lastChapter = episode.Credits == 0 ? string.Empty : Chapter("End Credits", episode.Credits, 8_500);
                await EndToEndMediaFixtures.MuxChaptersAsync(
                    source,
                    Path.Combine(season, episode.File),
                    coldOpen + Chapter(episode.Label, episode.Start, episode.End) + Chapter("Story", episode.End, episode.Credits == 0 ? 8_500 : episode.Credits) + lastChapter,
                    cancellationToken);
            }

            var body = new AddVirtualFolderDto
            {
                LibraryOptions = new LibraryOptions
                {
                    PathInfos = [new MediaPathInfo(television)],
                    UseOnlineSources = false,
                },
            };
            using var added = await client.PostAsJsonAsync("Library/VirtualFolders?collectionType=tvshows&refreshLibrary=false&name=ChapterIntros", body, JsonDefaults.Options, cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, added.StatusCode);
            await scans.ScanAsync(new Progress<double>(), cancellationToken);

            foreach (var expectation in episodes)
            {
                var episode = Assert.IsType<Episode>(Assert.Single(catalogue.GetItemList(new InternalItemsQuery { Path = Path.Combine(season, expectation.File) })));
                var mediaSource = Assert.Single(sources.GetStaticMediaSources(episode));
                Assert.Equal(expectation.Label == "Intro", mediaSource.HasSegments);
                var route = $"MediaSegments/{mediaSource.Id}";
                var result = await client.GetFromJsonAsync<QueryResult<MediaSegmentDto>>(route, JsonDefaults.Options, cancellationToken);
                Assert.NotNull(result);
                if (expectation.Label != "Intro")
                {
                    Assert.Empty(result.Items);
                    continue;
                }

                var intro = Assert.Single(result.Items, segment => segment.Type == MediaSegmentType.Intro);
                Assert.Equal(episode.Id, intro.ItemId);
                Assert.Equal(TimeSpan.FromMilliseconds(expectation.Start).Ticks, intro.StartTicks);
                Assert.Equal(TimeSpan.FromMilliseconds(expectation.End).Ticks, intro.EndTicks);

                var outros = await client.GetFromJsonAsync<QueryResult<MediaSegmentDto>>(route + "?includeSegmentTypes=Outro", JsonDefaults.Options, cancellationToken);
                Assert.NotNull(outros);
                (long, long)[] expectedCredits = expectation.Credits == 0 ? [] : [(TimeSpan.FromMilliseconds(expectation.Credits).Ticks, episode.RunTimeTicks!.Value)];
                Assert.Equal(expectedCredits, outros.Items.Select(segment => (segment.StartTicks, segment.EndTicks)));
            }

            var firstPath = Path.Combine(season, episodes[0].File);
            var first = Assert.IsType<Episode>(Assert.Single(catalogue.GetItemList(new InternalItemsQuery { Path = firstPath })));

            // What an administrator says comes first, "no intro" included, until it is forgotten or the file changes.
            var correction = $"MediaSegments/{first.Id}/Intro";
            await SetIntroAsync(2, 5, HttpStatusCode.NoContent);
            var corrected = Assert.Single(await SegmentsOfFirstAsync());
            Assert.Equal(MediaSegmentOrigin.Manual, corrected.Origin);
            Assert.Equal((TimeSpan.FromSeconds(2).Ticks, TimeSpan.FromSeconds(5).Ticks), (corrected.StartTicks, corrected.EndTicks));
            await SetIntroAsync(5, 2, HttpStatusCode.BadRequest);
            await SetIntroAsync(-1, 2, HttpStatusCode.BadRequest);
            await SetIntroAsync(2, 60, HttpStatusCode.BadRequest);

            // The credits are apart, and nothing else can be set.
            var credits = new SegmentTimesDto { StartTicks = TimeSpan.FromSeconds(6).Ticks, EndTicks = TimeSpan.FromSeconds(8).Ticks };
            foreach (var (type, expected) in new[] { ("Outro", HttpStatusCode.NoContent), ("Recap", HttpStatusCode.BadRequest) })
            {
                using var response = await client.PutAsJsonAsync($"MediaSegments/{first.Id}/{type}", credits, JsonDefaults.Options, cancellationToken);
                Assert.Equal(expected, response.StatusCode);
            }

            using (var withoutTimes = await client.PutAsJsonAsync($"MediaSegments/{first.Id}/Outro", new { }, cancellationToken))
            {
                Assert.Equal(HttpStatusCode.BadRequest, withoutTimes.StatusCode);
            }

            Assert.Equal([MediaSegmentType.Intro, MediaSegmentType.Outro], (await SegmentsOfFirstAsync()).Select(segment => segment.Type));
            using (var noCredits = await client.DeleteAsync($"MediaSegments/{first.Id}/Outro", cancellationToken))
            {
                Assert.Equal(HttpStatusCode.NoContent, noCredits.StatusCode);
            }

            await SetIntroAsync(0, 0, HttpStatusCode.NoContent);
            Assert.Empty(await SegmentsOfFirstAsync());
            Assert.False(Assert.Single(sources.GetStaticMediaSources(first)).HasSegments);
            using (var forgotten = await client.DeleteAsync(correction, cancellationToken))
            {
                Assert.Equal(HttpStatusCode.NoContent, forgotten.StatusCode);
            }

            Assert.Equal(MediaSegmentOrigin.Chapter, Assert.Single(await SegmentsOfFirstAsync()).Origin);
            await SetIntroAsync(2, 5, HttpStatusCode.NoContent);

            await EndToEndMediaFixtures.MuxChaptersAsync(source, firstPath, Chapter("Story", 0, 8_500), cancellationToken);
            File.SetLastWriteTimeUtc(firstPath, DateTime.UtcNow.AddSeconds(2));
            await scans.ScanAsync(new Progress<double>(), cancellationToken);

            Assert.Empty(await SegmentsOfFirstAsync());

            async Task<IReadOnlyList<MediaSegmentDto>> SegmentsOfFirstAsync()
            {
                var segments = await client.GetFromJsonAsync<QueryResult<MediaSegmentDto>>($"MediaSegments/{first.Id}", JsonDefaults.Options, cancellationToken);
                return segments!.Items;
            }

            async Task SetIntroAsync(int start, int end, HttpStatusCode expected)
            {
                var intro = new SegmentTimesDto { StartTicks = TimeSpan.FromSeconds(start).Ticks, EndTicks = TimeSpan.FromSeconds(end).Ticks };
                using var response = await client.PutAsJsonAsync(correction, intro, JsonDefaults.Options, cancellationToken);
                Assert.Equal(expected, response.StatusCode);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string Chapter(string title, int start, int end)
        => FormattableString.Invariant($"[CHAPTER]\nTIMEBASE=1/1000\nSTART={start}\nEND={end}\ntitle={title}\n");
}
