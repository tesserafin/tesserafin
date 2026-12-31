using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Tesserafin.Adoption.Capture;
using Tesserafin.Adoption.Plex;
using Xunit;

namespace Tesserafin.Adoption.Tests;

/// <summary>
/// The capture against a real, disposable Plex container seeded by <c>ci/adoption/rehearse-plex-capture.sh</c>.
/// Skipped unless that script runs it.
/// </summary>
/// <remarks>
/// The fixture: the film A in two versions, which the owner watched, the film B, where the owner stopped at two
/// minutes, and an episode, where the other account stopped at three minutes.
/// </remarks>
[Trait("Category", "PlexRehearsal")]
public sealed class PlexRehearsalTests
{
    [Fact]
    public async Task RealPlex_GivesTheStateOfEveryAccount()
    {
        var url = Environment.GetEnvironmentVariable("ADOPTION_REHEARSAL_PLEX_URL");
        if (string.IsNullOrEmpty(url))
        {
            Assert.Skip("Run by ci/adoption/rehearse-plex-capture.sh only.");
        }

        var folder = Directory.CreateTempSubdirectory("tesserafin-plex-rehearsal-").FullName;
        try
        {
            using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
            var reader = PlexCapturer.CreateReader(client, SourceEndpointPolicy.ParseServerUrl(url), "a-server-without-an-account-takes-any");

            var capture = await PlexCapturer.CaptureAsync(reader, folder, TestContext.Current.CancellationToken);

            Assert.Equal(["1", "4242"], capture.Users.Select(user => user.Id));
            Assert.Equal(["Films movies /data/films", "Series tvshows /data/series"], capture.Libraries.Select(library => $"{library.Name} {library.CollectionType} {library.Locations.Single()}"));

            var states = capture.States.ToDictionary(pair => pair.Key, pair => pair.Value.ToDictionary(state => capture.Items.Single(item => item.Id == state.ItemId).Path!, state => state.State));
            Assert.All(capture.Items, item => Assert.InRange(item.RunTimeTicks!.Value, TimeSpan.FromMinutes(9).Ticks, TimeSpan.FromMinutes(12).Ticks));

            var watched = states["1"].Single(state => state.Key.StartsWith("/data/films/A (2020)/", StringComparison.Ordinal)).Value;
            Assert.True(watched is { Played: true, PlayCount: 1, PlaybackPositionTicks: 0 });
            Assert.InRange(watched.LastPlayedDate!.Value, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(1));
            var begun = states["1"]["/data/films/B (2021)/B (2021).mp4"];
            Assert.True(begun is { Played: false, PlayCount: 0 });
            Assert.Equal(TimeSpan.FromMinutes(2).Ticks, begun.PlaybackPositionTicks);
            var member = Assert.Single(states["4242"]);
            Assert.Equal("/data/series/S/Season 01/S - S01E01.mp4", member.Key);
            Assert.Equal(TimeSpan.FromMinutes(3).Ticks, member.Value.PlaybackPositionTicks);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
