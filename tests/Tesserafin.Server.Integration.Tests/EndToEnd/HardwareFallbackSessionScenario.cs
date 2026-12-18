using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Api.Models.PlaybackSessionDtos;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Persistence;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Playback.Decision;
using Tesserafin.Server.Integration.Tests.PlaybackCredentials;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.EndToEnd;

/// <summary>
/// A real-server Sessions scenario: the server starts with VAAPI selected; every HLS transcode
/// that asks for VAAPI fails the way a lost device does. The session's segment request answers
/// 410 with a software recovery, the client does what the Web player does (release the session,
/// plan a new one from the same position), and the new session is encoded in software, while the
/// administrator's configuration still says VAAPI. Each derived class runs it against one
/// driver answer to the startup vendor probe (<see cref="FailingVaapiFactory"/>).
/// </summary>
public abstract class HardwareFallbackSessionScenario : IAsyncLifetime
{
    private const int FixtureSeconds = 12;
    private const string Password = "fallback-password";
    private const string RecoveryHeader = "X-Tesserafin-Playback-Recovery";

    private readonly FailingVaapiFactory _factory;
    private HttpClient _admin = null!;
    private string _workDir = null!;

    protected HardwareFallbackSessionScenario(FailingVaapiFactory factory)
    {
        _factory = factory;
    }

    public async ValueTask InitializeAsync()
    {
        _admin = _factory.CreateClient();
        _admin.Timeout = TimeSpan.FromSeconds(120);
        var (accessToken, _) = await _factory.EnsureAuthenticatedAsync();
        _admin.DefaultRequestHeaders.AddAuthHeader(accessToken);
        _workDir = Directory.CreateTempSubdirectory("consol-fallback-e2e-").FullName;
    }

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        _admin.Dispose();
        try
        {
            Directory.Delete(_workDir, recursive: true);
        }
        catch (IOException)
        {
        }

        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task SessionTranscode_HardwareFails_IsRecoveredInSoftwareByANewSession()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "VAAPI is a Linux backend, and the failing FFmpeg stand-in is a shell script.");

        // The server chose VAAPI at startup, from the stand-in's successful probe.
        Assert.Equal("vaapi", await ConfiguredBackendAsync());

        var (client, userId) = await SignInAsync("fallback-viewer");
        var itemId = await SeedMpeg2FilmAsync();

        // A video the client does not decode: the session encodes it, on the hardware in force.
        var failing = await CreateSessionAsync(client, itemId, userId, "fallback-hardware-ps");
        Assert.Equal(PlaybackMethod.Transcode, failing.Method);
        Assert.Contains(TransformKind.TranscodeVideo, failing.Transforms);
        var failingPlaylist = await ReadPlaylistAsync(client, (await GetDescriptorAsync(client, failing.Id)).Url);

        // The hardware transcode fails; the segment request says so and offers software.
        using (var segment = await client.GetAsync(failingPlaylist.Segments[0], TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Gone, segment.StatusCode);
            Assert.True(segment.Headers.TryGetValues(RecoveryHeader, out var recovery), "no recovery header on the failed segment");
            Assert.Equal("software", Assert.Single(recovery));
        }

        var hardwareAttempts = await File.ReadAllLinesAsync(_factory.FailedCommandsFile, TestContext.Current.CancellationToken);
        Assert.NotEmpty(hardwareAttempts);
        Assert.All(hardwareAttempts, command => Assert.Contains("-init_hw_device vaapi", command, StringComparison.Ordinal));
        Assert.All(hardwareAttempts, AssertHardwareAttempt);

        // What the Web player does on that answer: release the session, plan a new one.
        await StopAsync(client, failing.Id);
        var recovered = await CreateSessionAsync(client, itemId, userId, "fallback-software-ps");
        Assert.Equal(PlaybackMethod.Transcode, recovered.Method);
        var playlist = await ReadPlaylistAsync(client, (await GetDescriptorAsync(client, recovered.Id)).Url);
        var init = await GetBytesAsync(client, playlist.Init);
        var first = await GetBytesAsync(client, playlist.Segments[0]);
        Assert.NotEmpty(await GetBytesAsync(client, playlist.Segments[^1]));

        var produced = Path.Combine(_workDir, "recovered.mp4");
        await File.WriteAllBytesAsync(produced, [.. init, .. first], TestContext.Current.CancellationToken);
        Assert.Contains("video,h264", (await EndToEndMediaFixtures.ProbeStreamsAsync(produced)).Select(line => string.Join(',', line.Split(',').Take(2))));

        // Encoded in software: no hardware attempt since the recovery, and the job that served
        // the new session names no VAAPI device.
        Assert.Equal(hardwareAttempts.Length, (await File.ReadAllLinesAsync(_factory.FailedCommandsFile, TestContext.Current.CancellationToken)).Length);
        var software = await LastFfmpegCommandAsync(itemId);
        Assert.DoesNotContain("-init_hw_device", software, StringComparison.Ordinal);
        Assert.DoesNotContain("_vaapi", software, StringComparison.Ordinal);
        Assert.Contains("libx264", software, StringComparison.Ordinal);

        // The administrator's choice is untouched: hardware is withheld for this process only.
        Assert.Equal("vaapi", await ConfiguredBackendAsync());
        await StopAsync(client, recovered.Id);
    }

    /// <summary>
    /// Checks what a derived scenario expects of each failed hardware command, beyond the device
    /// being opened at all.
    /// </summary>
    /// <param name="command">The failed command's arguments.</param>
    protected virtual void AssertHardwareAttempt(string command)
    {
    }

    private async Task<string> ConfiguredBackendAsync()
    {
        var encoding = JsonNode.Parse(await _admin.GetStringAsync("System/Configuration/encoding", TestContext.Current.CancellationToken))!;
        return encoding["HardwareAccelerationType"]!.GetValue<string>();
    }

    private async Task<string> LastFfmpegCommandAsync(Guid itemId)
    {
        var logDirectory = _factory.Services.GetRequiredService<IApplicationPaths>().LogDirectoryPath;
        var log = Directory.EnumerateFiles(logDirectory, "FFmpeg.*.log")
            .Where(path => Path.GetFileName(path).Contains(itemId.ToString("N"), StringComparison.OrdinalIgnoreCase))
            .OrderBy(File.GetLastWriteTimeUtc)
            .Last();
        return await File.ReadAllTextAsync(log, TestContext.Current.CancellationToken);
    }

    private async Task<Guid> SeedMpeg2FilmAsync()
    {
        var path = await EndToEndMediaFixtures.CreateFilmAsync(_workDir, $"film-{Guid.NewGuid():N}.mkv", FixtureSeconds, "mpeg2video", "aac");
        List<MediaStream> streams =
        [
            new MediaStream { Index = 0, Type = MediaStreamType.Video, Codec = "mpeg2video", Width = EndToEndMediaFixtures.Width, Height = EndToEndMediaFixtures.Height, IsDefault = true },
            new MediaStream { Index = 1, Type = MediaStreamType.Audio, Codec = "aac", Channels = 2, IsDefault = true },
        ];
        return LibraryItemSeeder.SeedVideo(
            _factory.Services.GetRequiredService<IItemWriteCommands>(),
            _factory.Services.GetRequiredService<IMediaStreamRepository>(),
            path,
            "mkv",
            streams,
            "Hardware fallback film " + Guid.NewGuid(),
            runTimeTicks: TimeSpan.FromSeconds(FixtureSeconds).Ticks);
    }

    private static async Task<PlaybackSessionResponse> CreateSessionAsync(HttpClient client, Guid itemId, Guid userId, string playSessionId)
    {
        var (capabilities, constraints) = EndToEndCapabilityPresets.BrowserRemuxOverHls();
        var request = new CreatePlaybackSessionRequest(itemId, userId, capabilities, constraints, PlaySessionId: playSessionId);
        using var response = await client.PostAsJsonAsync("Playback/Sessions", request, JsonDefaults.Options, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, FormattableString.Invariant($"POST Playback/Sessions: {(int)response.StatusCode} {body}"));
        return JsonSerializer.Deserialize<PlaybackSessionResponse>(body, JsonDefaults.Options)!;
    }

    private static async Task<PlaybackSessionStreamDescriptor> GetDescriptorAsync(HttpClient client, Guid sessionId)
    {
        using var response = await client.GetAsync(FormattableString.Invariant($"Playback/Sessions/{sessionId:N}/Stream?startTimeTicks=0"), TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, FormattableString.Invariant($"GET .../Stream: {(int)response.StatusCode} {body}"));
        return JsonSerializer.Deserialize<PlaybackSessionStreamDescriptor>(body, JsonDefaults.Options)!;
    }

    private static async Task StopAsync(HttpClient client, Guid sessionId)
    {
        using var stop = await client.DeleteAsync(FormattableString.Invariant($"Playback/Sessions/{sessionId:N}"), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, stop.StatusCode);
    }

    private static async Task<(string Init, List<string> Segments)> ReadPlaylistAsync(HttpClient client, string url)
    {
        var body = await client.GetStringAsync(url, TestContext.Current.CancellationToken);
        Assert.StartsWith("#EXTM3U", body, StringComparison.Ordinal);
        var directory = url[..(url.IndexOf('?', StringComparison.Ordinal) is var query and >= 0 ? query : url.Length)];
        directory = directory[..(directory.LastIndexOf('/') + 1)];
        var lines = body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var map = Assert.Single(lines, line => line.StartsWith("#EXT-X-MAP:URI=\"", StringComparison.Ordinal));
        var init = directory + map["#EXT-X-MAP:URI=\"".Length..map.LastIndexOf('"')];
        var segments = lines.Where(line => !line.StartsWith('#')).Select(line => directory + line).ToList();
        Assert.NotEmpty(segments);
        return (init, segments);
    }

    private static async Task<byte[]> GetBytesAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, FormattableString.Invariant($"GET '{url}': {(int)response.StatusCode}"));
        return body;
    }

    private async Task<(HttpClient Client, Guid UserId)> SignInAsync(string name)
    {
        UserDto created;
        using (var response = await _admin.PostAsJsonAsync("/Users/New", new { Name = name, Password }, JsonDefaults.Options, TestContext.Current.CancellationToken))
        {
            response.EnsureSuccessStatusCode();
            created = (await response.Content.ReadFromJsonAsync<UserDto>(JsonDefaults.Options, TestContext.Current.CancellationToken))!;
        }

        var deviceId = "device-" + name;
        using var anonymous = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/Users/AuthenticateByName");
        request.Headers.TryAddWithoutValidation(AuthHelper.AuthHeaderName, MediaBoundaryFixture.AuthorizationHeader(deviceId, null));
        request.Content = JsonContent.Create(new { Username = name, Pw = Password }, options: JsonDefaults.Options);
        using var authenticated = await anonymous.SendAsync(request, TestContext.Current.CancellationToken);
        authenticated.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await authenticated.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var client = _factory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(120);
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            AuthHelper.AuthHeaderName,
            MediaBoundaryFixture.AuthorizationHeader(deviceId, document.RootElement.GetProperty("AccessToken").GetString()));
        return (client, created.Id);
    }
}
