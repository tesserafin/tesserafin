using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Adoption.Capture;
using Tesserafin.Adoption.Jellyfin;
using Tesserafin.Controller.Adoption;
using Tesserafin.Model.Adoption;
using Xunit;

namespace Tesserafin.Adoption.Tests;

public sealed class JellyfinCaptureTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("10.11.0", true)]
    [InlineData("10.11.11", true)]
    [InlineData("12.0", true)]
    [InlineData("12.0.0", true)]
    [InlineData("12.4.0", true)]
    [InlineData("10.10.7", false)]
    [InlineData("10.12.0", false)]
    [InlineData("13.0.0", false)]
    [InlineData("0.3.0", false)]
    [InlineData("next", false)]
    [InlineData(null, false)]
    public void VersionGate_AcceptsOnly_10_11_And_12(string? version, bool expected)
        => Assert.Equal(expected, JellyfinSourceVersion.IsSupported(version));

    [Theory]
    [InlineData("http://192.168.1.10:8096")]
    [InlineData("http://10.0.0.5:8096/jellyfin")]
    [InlineData("http://127.0.0.1:8096")]
    [InlineData("http://[::1]:8096")]
    [InlineData("http://[fd00::5]:8096")]
    [InlineData("http://localhost:8096")]
    [InlineData("http://jellyfin:8096")]
    [InlineData("http://nas.local:8096")]
    [InlineData("http://media.home.arpa")]
    [InlineData("https://jellyfin.example.com")]
    public void Endpoint_Accepts(string url)
        => Assert.NotNull(SourceEndpointPolicy.ParseServerUrl(url));

    [Theory]
    [InlineData("http://jellyfin.example.com", "source-url-https-required")]
    [InlineData("http://8.8.8.8:8096", "source-url-https-required")]
    [InlineData("https://user:pass@jellyfin.example.com", "source-url-invalid")]
    [InlineData("https://jellyfin.example.com/?api_key=x", "source-url-invalid")]
    [InlineData("ftp://jellyfin.example.com", "source-url-invalid")]
    [InlineData("/relative", "source-url-invalid")]
    [InlineData("", "source-url-invalid")]
    public void Endpoint_Refuses(string url, string code)
        => Assert.Equal(code, Assert.Throws<AdoptionRequestException>(() => SourceEndpointPolicy.ParseServerUrl(url)).Code);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc\"def")]
    [InlineData("abc\r\nX-Injected: 1")]
    [InlineData("abc def")]
    public void ApiKey_Refuses(string key)
        => Assert.Equal("source-key-invalid", Assert.Throws<AdoptionRequestException>(() => SourceEndpointPolicy.ValidateApiKey(key)).Code);

    [Fact]
    public async Task Capture_ReadsInventoryAndOnlyStatefulItems_WithTheAuthorizationHeaderOnly()
    {
        var jellyfin = Library();

        var capture = await CaptureAsync(jellyfin);

        Assert.Equal("12.4.0", capture.Version);
        Assert.Equal(2, capture.Users.Count);
        Assert.Equal(600, capture.Items.Count);
        var alice = capture.States["u1"];
        Assert.Equal(["m0000", "m0001"], alice.Select(s => s.ItemId));
        Assert.True(alice[0].State.Played);
        Assert.True(alice[0].State.IsFavorite);
        Assert.Equal(new DateTime(2026, 11, 2, 20, 30, 0, DateTimeKind.Utc), alice[0].State.LastPlayedDate);
        Assert.Equal(1234567L, alice[1].State.PlaybackPositionTicks);
        Assert.Empty(capture.States["u2"]);

        Assert.All(jellyfin.Requests, r =>
        {
            Assert.Equal(HttpMethod.Get, r.Method);
            Assert.False(r.Headers.Contains("X-Emby-Token"));
            Assert.DoesNotContain(FakeJellyfin.Key, r.RequestUri!.ToString(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Capture_RefusesAnUnsupportedVersion_BeforeSendingTheKey()
    {
        var jellyfin = Library();
        jellyfin.Version = "10.10.7";

        Assert.Equal(AdoptionFailureReason.UnsupportedVersion, await FailureAsync(jellyfin));
        Assert.All(jellyfin.Requests, r =>
        {
            Assert.EndsWith("/System/Info/Public", r.RequestUri!.AbsolutePath, StringComparison.Ordinal);
            Assert.Null(r.Headers.Authorization);
        });
    }

    [Fact]
    public async Task Capture_RefusesAnotherProduct()
    {
        var jellyfin = Library();
        jellyfin.ProductName = "Emby Server";

        Assert.Equal(AdoptionFailureReason.WrongServer, await FailureAsync(jellyfin));
    }

    [Fact]
    public async Task Capture_ReportsAWrongKey()
        => Assert.Equal(AdoptionFailureReason.Unauthorized, await FailureAsync(Library(), key: "wrong-key"));

    [Fact]
    public async Task Capture_RefusesRedirects()
    {
        var jellyfin = Library();
        jellyfin.Override = r => r.RequestUri!.AbsolutePath.EndsWith("/Users", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("http://evil.example/") } }
            : null;

        Assert.Equal(AdoptionFailureReason.Redirected, await FailureAsync(jellyfin));
    }

    [Fact]
    public async Task Capture_RefusesALibraryThatChangesDuringTheInventory()
    {
        var jellyfin = Library();
        jellyfin.AfterInventoryPage = start =>
        {
            if (start == 0)
            {
                jellyfin.Items.Add(new FakeJellyfin.FakeItem("late", "Movie", "late", "/srv/films/late.mkv", [], 1));
            }
        };

        Assert.Equal(AdoptionFailureReason.SourceChanged, await FailureAsync(jellyfin));
    }

    [Fact]
    public async Task Capture_FindsTheWatchedFilmsOfACollection()
    {
        var jellyfin = Library();
        jellyfin.Collection.UnionWith(["m0000", "m0002"]);

        var capture = await CaptureAsync(jellyfin);

        Assert.Equal(600, capture.Items.Count);
        Assert.All(capture.Items, item => Assert.Equal("Movie", item.Type));
        Assert.Contains(capture.States["u1"], state => state.ItemId == "m0000" && state.State.Played);
    }

    [Fact]
    public async Task Capture_ReportsAnUnreachableServer()
    {
        var jellyfin = Library();
        jellyfin.Override = _ => throw new HttpRequestException("connection refused to http://192.168.1.10:8096 with " + FakeJellyfin.Key);

        Assert.Equal(AdoptionFailureReason.Unreachable, await FailureAsync(jellyfin));
    }

    internal static FakeJellyfin Library()
    {
        var jellyfin = new FakeJellyfin();
        jellyfin.Users.Add(("u1", "Alice"));
        jellyfin.Users.Add(("u2", "Bob"));
        jellyfin.Folders.Add(("Films", ["/srv/films"]));
        for (var i = 0; i < 600; i++)
        {
            var id = "m" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
            jellyfin.Items.Add(new FakeJellyfin.FakeItem(id, "Movie", id, "/srv/films/" + id + ".mkv", new Dictionary<string, string> { ["Tmdb"] = id }, 70 * TimeSpan.TicksPerMinute));
        }

        jellyfin.States[("u1", "m0000")] = (true, 2, true, 0, "2026-11-02T20:30:00.0000000Z");
        jellyfin.States[("u1", "m0001")] = (false, 0, false, 1234567, null);
        return jellyfin;
    }

    private static async Task<SourceCapture> CaptureAsync(FakeJellyfin jellyfin, string key = FakeJellyfin.Key)
    {
        using var client = new HttpClient(jellyfin, disposeHandler: false);
        var reader = JellyfinCapturer.CreateReader(client, SourceEndpointPolicy.ParseServerUrl("http://192.168.1.10:8096"), key);
        return await JellyfinCapturer.CaptureAsync(reader, Ct);
    }

    private static async Task<AdoptionFailureReason> FailureAsync(FakeJellyfin jellyfin, string key = FakeJellyfin.Key)
        => (await Assert.ThrowsAsync<CaptureException>(() => CaptureAsync(jellyfin, key))).Reason;
}
