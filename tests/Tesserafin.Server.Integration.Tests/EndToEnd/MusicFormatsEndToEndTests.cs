using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Api.Models.LibraryStructureDto;
using Tesserafin.Api.Models.PlaybackSessionDtos;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Persistence;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Configuration;
using Tesserafin.Playback.Decision;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.EndToEnd;

/// <summary>
/// Puts a tone in each format of music in a library, plays each as a browser does, and listens: the same
/// note comes out, at the same speed.
/// </summary>
public sealed class MusicFormatsEndToEndTests(SessionsApplicationFactory factory) : IClassFixture<SessionsApplicationFactory>
{
    private const int NoteHertz = 440;
    private const int SamplesPerSecond = 16000;

    private static readonly string _music = Path.Combine(AppContext.BaseDirectory, "Test Data", "music");

    [Fact(Timeout = 300_000)]
    public async Task EveryFormatOfMusic_IsHeard()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(60);
        var (token, userId) = await factory.EnsureAuthenticatedAsync();
        client.DefaultRequestHeaders.AddAuthHeader(token);

        var directory = Directory.CreateTempSubdirectory("music-formats-").FullName;
        try
        {
            var names = Directory.GetFiles(_music).Where(file => !file.EndsWith(".md", StringComparison.Ordinal)).Select(file => Path.GetFileName(file)!).Order(StringComparer.Ordinal).ToList();
            foreach (var name in names)
            {
                File.Copy(Path.Combine(_music, name), Path.Combine(directory, name));
            }

            var body = new AddVirtualFolderDto { LibraryOptions = new LibraryOptions { PathInfos = [new MediaPathInfo(directory)], UseOnlineSources = false } };
            using var added = await client.PostAsJsonAsync("Library/VirtualFolders?collectionType=music&refreshLibrary=false&name=MusicFormats", body, JsonDefaults.Options, cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, added.StatusCode);
            await factory.Services.GetRequiredService<ILibraryScanCoordinator>().ScanAsync(new Progress<double>(), cancellationToken);

            var catalogue = factory.Services.GetRequiredService<IItemRepository>();
            var wrong = new List<string>();
            foreach (var name in names)
            {
                if (catalogue.GetItemList(new InternalItemsQuery { Path = Path.Combine(directory, name) }) is not [Audio track])
                {
                    wrong.Add($"{name}: not in the library");
                    continue;
                }

                try
                {
                    var (hertz, seconds) = await ListenAsync(client, userId, track.Id, directory, cancellationToken);
                    var said = TimeSpan.FromTicks(track.RunTimeTicks ?? 0).TotalSeconds;
                    if (Math.Abs(hertz - NoteHertz) > 5 || Math.Abs(seconds - said) > 0.15)
                    {
                        wrong.Add($"{name}: {hertz:0} Hz is heard for {seconds:0.00} s, and it is said to last {said:0.00} s");
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // The others are listened to all the same.
                    wrong.Add($"{name}: {e.Message}");
                }
            }

            Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Plays a track from its start to its end, and returns the note that is heard and for how long.</summary>
    private static async Task<(double Hertz, double Seconds)> ListenAsync(HttpClient client, Guid userId, Guid trackId, string directory, CancellationToken cancellationToken)
    {
        var (capabilities, constraints) = EndToEndCapabilityPresets.AudioTranscodeOverHls();
        var request = new CreatePlaybackSessionRequest(trackId, userId, capabilities, constraints, PlaySessionId: $"listen-{trackId:N}");
        using var created = await client.PostAsJsonAsync("Playback/Sessions", request, JsonDefaults.Options, cancellationToken);
        var session = await ReadAsync<PlaybackSessionResponse>(created, cancellationToken);
        try
        {
            using var described = await client.GetAsync(FormattableString.Invariant($"Playback/Sessions/{session.Id:N}/Stream?startTimeTicks=0"), cancellationToken);
            var stream = await ReadAsync<PlaybackSessionStreamDescriptor>(described, cancellationToken);

            var heard = Path.Combine(directory, $"{trackId:N}.heard");
            await using (var file = File.Create(heard))
            {
                foreach (var address in stream.Protocol == StreamingProtocol.Hls ? await ReadPlaylistAsync(client, stream.Url, cancellationToken) : [stream.Url])
                {
                    await file.WriteAsync(await client.GetByteArrayAsync(address, cancellationToken), cancellationToken);
                }
            }

            var samples = await DecodeAsync(heard, cancellationToken);
            return (NoteOf(samples), (double)samples.Length / SamplesPerSecond);
        }
        finally
        {
            using var stopped = await client.DeleteAsync(FormattableString.Invariant($"Playback/Sessions/{session.Id:N}"), CancellationToken.None);
        }
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(cancellationToken)}");
        }

        return (await response.Content.ReadFromJsonAsync<T>(JsonDefaults.Options, cancellationToken))!;
    }

    private static async Task<IEnumerable<string>> ReadPlaylistAsync(HttpClient client, string address, CancellationToken cancellationToken)
    {
        var lines = (await client.GetStringAsync(address, cancellationToken)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var folder = address[..address.IndexOf("main.m3u8", StringComparison.Ordinal)];
        var first = lines.Single(line => line.StartsWith("#EXT-X-MAP:URI=\"", StringComparison.Ordinal)).Split('"')[1];
        return lines.Where(line => !line.StartsWith('#')).Prepend(first).Select(line => folder + line);
    }

    private static async Task<short[]> DecodeAsync(string path, CancellationToken cancellationToken)
    {
        using var ffmpeg = Process.Start(new ProcessStartInfo(
            E2eApplicationFactory.FfmpegPath,
            ["-v", "quiet", "-i", path, "-ac", "1", "-ar", SamplesPerSecond.ToString(CultureInfo.InvariantCulture), "-f", "s16le", "-"])
        {
            RedirectStandardOutput = true
        })!;
        using var sound = new MemoryStream();
        await ffmpeg.StandardOutput.BaseStream.CopyToAsync(sound, cancellationToken);
        await ffmpeg.WaitForExitAsync(cancellationToken);
        return MemoryMarshal.Cast<byte, short>(sound.ToArray()).ToArray();
    }

    /// <summary>The loudest of the notes between 200 and 1000 Hz, or 0 when nothing is heard.</summary>
    private static double NoteOf(short[] samples)
    {
        if (!samples.Any(sample => Math.Abs((int)sample) > 200))
        {
            return 0;
        }

        return Enumerable.Range(100, 400).Select(half => half * 2).MaxBy(hertz =>
        {
            var wave = Complex.Zero;
            for (var index = 0; index < samples.Length; index++)
            {
                wave += Complex.FromPolarCoordinates(samples[index], 2 * Math.PI * hertz * index / SamplesPerSecond);
            }

            return wave.Magnitude;
        });
    }
}
