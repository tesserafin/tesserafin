using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Adoption.Capture;
using Tesserafin.Adoption.Planning;
using Tesserafin.Adoption.Plex;
using Tesserafin.Model.Adoption;
using Xunit;

namespace Tesserafin.Adoption.Tests;

public sealed class PlexCaptureTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tesserafin-plex-tests-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, true);

    [Theory]
    [InlineData("1.43.6.11212-fa660d0cd", true)]
    [InlineData("1.40.0.7998-c29d4c0c8", true)]
    [InlineData("1.39.9.1-a", false)]
    [InlineData("2.0.0.1-a", false)]
    [InlineData("next", false)]
    [InlineData(null, false)]
    public void VersionGate(string? version, bool expected)
        => Assert.Equal(expected, PlexCapturer.IsSupported(version));

    [Fact]
    public async Task Capture_ReadsEveryAccountAndEveryFile_AndNeverSendsTheTokenBeforeItKnowsPlex()
    {
        var plex = new FakePlex();
        var capture = await CaptureAsync(plex);

        Assert.Equal(("555be3bd", "Living room", "1.43.6.11212-fa660d0cd"), (capture.ServerId, capture.ServerName, capture.Version));
        Assert.Equal([("1", "Owner"), ("4242", "Alice")], capture.Users.Select(u => (u.Id, u.Name)));
        Assert.Equal(
            ["Films movies /data/films,/data/films-4k", "Family films movies /data/films", "Series tvshows /data/series", "Music music /data/music"],
            capture.Libraries.Select(l => $"{l.Name} {l.CollectionType} {string.Join(',', l.Locations)}"));

        // The trailer, the series itself, the film in the trash and the second copy of a shared folder are not there.
        Assert.Equal(
            [("10", "Movie", "/data/films/A.mkv"), ("11", "Movie", "/data/films/B.mkv"), ("14", "Episode", "/data/series/E.cd1.mkv"), ("15", "Audio", "/data/music/T.flac")],
            capture.Items.Select(i => (i.Id, i.Type, i.Path)));
        var film = capture.Items[0];
        Assert.Equal(TimeSpan.FromMinutes(100).Ticks, film.RunTimeTicks);
        Assert.Equal(new CapturedVersion("/data/films-4k/A.mkv", TimeSpan.FromMinutes(110).Ticks), Assert.Single(film.OtherVersions!));
        Assert.Equal([("Imdb", "tt0133093"), ("Tmdb", "603")], film.ProviderIds.OrderBy(p => p.Key).Select(p => (p.Key, p.Value)));
        Assert.Null(capture.Items[1].RunTimeTicks);

        Assert.Equal(
            [
                new CapturedState("10", new() { Played = true, PlayCount = 2, LastPlayedDate = DateTime.UnixEpoch.AddSeconds(1798734348) }),
                new CapturedState("11", new() { PlaybackPositionTicks = 90 * TimeSpan.TicksPerSecond, LastPlayedDate = DateTime.UnixEpoch.AddSeconds(1798734349) })
            ],
            capture.States["1"]);
        Assert.Equal(
            [new CapturedState("14", new() { Played = true, PlayCount = 1, PlaybackPositionTicks = 120 * TimeSpan.TicksPerSecond, LastPlayedDate = DateTime.UnixEpoch.AddSeconds(1798734281) })],
            capture.States["4242"]);

        Assert.Equal(["/identity", "/", "/diagnostics/databases"], plex.Requests.Select(r => r.RequestUri!.PathAndQuery));
        Assert.False(plex.Requests[0].Headers.Contains("X-Plex-Token"));
        Assert.All(plex.Requests, r => Assert.DoesNotContain(FakePlex.Token, r.RequestUri!.AbsoluteUri, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{"MediaContainer":{"machineIdentifier":"a","version":"1.32.0.1-a"}}""", AdoptionFailureReason.UnsupportedVersion)]
    [InlineData("""{"MediaContainer":{"version":"1.43.0.1-a"}}""", AdoptionFailureReason.WrongServer)]
    [InlineData("<html></html>", AdoptionFailureReason.WrongServer)]
    public async Task Capture_RefusesAnotherServer_WithoutTheToken(string identity, AdoptionFailureReason reason)
    {
        var plex = new FakePlex { Identity = identity };
        Assert.Equal(reason, await FailureAsync(plex));
        Assert.Equal("/identity", Assert.Single(plex.Requests).RequestUri!.PathAndQuery);
    }

    [Fact]
    public async Task Capture_RefusesWhatIsNotADatabaseOfPlex()
    {
        Assert.Equal(AdoptionFailureReason.Unauthorized, await FailureAsync(new FakePlex(), "another-token"));
        Assert.Equal(AdoptionFailureReason.InvalidResponse, await FailureAsync(new FakePlex { Archive = Encoding.UTF8.GetBytes("not an archive") }));
        Assert.Equal(AdoptionFailureReason.InvalidResponse, await FailureAsync(new FakePlex { Content = "CREATE TABLE other (id INTEGER)" }));
        Assert.Equal(AdoptionFailureReason.InvalidResponse, await FailureAsync(new FakePlex { Content = "CREATE TABLE metadata_item_settings (id INTEGER)" }));
    }

    [Fact]
    public async Task Plan_TakesTheVersionThatIsHere()
    {
        var capture = await CaptureAsync(new FakePlex());
        var here = new TargetItem(Guid.NewGuid(), "Movie", "/library/4k/A.mkv", new Dictionary<string, string>(), TimeSpan.FromMinutes(110).Ticks);
        var mapping = new ValidatedMapping(
            capture.Users.ToDictionary(u => u.Id, u => new AdoptionUserMappingDto { SourceUserId = u.Id, Action = AdoptionUserAction.Create, NewAccountName = u.Name }),
            AdoptionPaths.ValidatePrefixes([new() { Source = "/data/films-4k", Target = "/library/4k" }]));

        var plan = AdoptionPlanner.Build(capture, [here], mapping, new NothingWatched());

        var film = plan.Records.Single(r => r.SourceItemId == "10");
        Assert.Equal((AdoptionRecordStatus.Import, here.Id, here.Path), (film.Status, film.TargetItemId, film.MappedPath));
        Assert.Equal(AdoptionRecordStatus.ItemUnmatched, plan.Records.Single(r => r.SourceItemId == "11").Status);
    }

    private async Task<SourceCapture> CaptureAsync(FakePlex plex, string token = FakePlex.Token)
    {
        using var client = new HttpClient(plex, disposeHandler: false);
        var folder = Directory.CreateDirectory(Path.Combine(_folder, Guid.NewGuid().ToString("N"))).FullName;
        return await PlexCapturer.CaptureAsync(PlexCapturer.CreateReader(client, SourceEndpointPolicy.ParseServerUrl("http://192.168.1.10:32400"), token), folder, Ct);
    }

    private async Task<AdoptionFailureReason> FailureAsync(FakePlex plex, string token = FakePlex.Token)
        => (await Assert.ThrowsAsync<CaptureException>(() => CaptureAsync(plex, token))).Reason;

    private sealed class NothingWatched : ITargetStateSource
    {
        public IReadOnlyDictionary<Guid, AdoptionUserStateDto> GetStates(Guid userId, IReadOnlyCollection<Guid> itemIds)
            => new Dictionary<Guid, AdoptionUserStateDto>();
    }
}
