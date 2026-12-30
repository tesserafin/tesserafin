using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.MediaSegments;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;

namespace Tesserafin.Server.Implementations.MediaSegments;

/// <summary>
/// Finds the intros and the credits of the series: a passage of sound that is in the beginning of several episodes in
/// a row, or in their end.
/// </summary>
/// <remarks>
/// An episode is only compared with its neighbours, so a series can change its music whenever it wants, and an
/// episode with a music of its own gets nothing. The fingerprints are kept in the cache: an episode is read once.
/// </remarks>
/// <param name="items">The items of the libraries.</param>
/// <param name="segments">Where they are stored.</param>
/// <param name="mediaEncoder">The FFmpeg build.</param>
/// <param name="ffmpeg">Runs FFmpeg.</param>
/// <param name="paths">The application paths.</param>
/// <param name="logger">The logger.</param>
public class SegmentFinder(
    IItemQueryService items,
    IMediaSegmentManager segments,
    IMediaEncoder mediaEncoder,
    IFfmpegProcessRunner ffmpeg,
    IApplicationPaths paths,
    ILogger<SegmentFinder> logger) : ISegmentFinder
{
    /// <summary>Raise it when a fingerprint or a comparison would give something else: all is looked at again.</summary>
    private const int Version = 1;

    /// <summary>
    /// The episodes before and after one that it is compared with, on each side. A season can have several intros,
    /// in no order: with only a few neighbours, the rarer ones stay alone.
    /// </summary>
    private const int Neighbours = 8;

    /// <summary>The words of the shortest passage that is worth a button.</summary>
    private const int Shortest = 15 * AudioFingerprint.WordsPerSecond;

    /// <summary>The words of the longest. More in common than that, and it is the same episode twice.</summary>
    private const int Longest = 150 * AudioFingerprint.WordsPerSecond;

    private static readonly TimeSpan _longestPart = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan _shortestEpisode = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan _margin = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan _longestRead = TimeSpan.FromMinutes(10);

    /// <inheritdoc />
    public async Task FindAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var series = items.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Series], Recursive = true });
        for (var i = 0; i < series.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var episodes = items.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Episode],
                AncestorIds = [series[i].Id],
                IsVirtualItem = false,
                Recursive = true
            });
            try
            {
                foreach (var type in new[] { MediaSegmentType.Intro, MediaSegmentType.Outro })
                {
                    await FindAsync(type, episodes.OfType<Episode>().Where(IsComparable), cancellationToken).ConfigureAwait(false);
                }
            }
            catch (IOException ex)
            {
                logger.LogWarning(ex, "Could not look for the intros and the credits of {Series}, trying again next time", series[i].Path);
            }

            progress.Report(100.0 * (i + 1) / series.Count);
        }
    }

    /// <summary>Whether the episode is a file on this computer, has a place in its series, and one timeline.</summary>
    private static bool IsComparable(Episode episode)
        => episode is { IsFileProtocol: true, VideoType: VideoType.VideoFile, IsShortcut: false, IsPlaceHolder: false, IsStacked: false, ParentIndexNumber: > 0, IndexNumber: not null }
            && episode.LocalAlternateVersions.Length == 0
            && episode.LinkedAlternateVersions.Length == 0
            && episode.RunTimeTicks > _shortestEpisode.Ticks;

    private async Task FindAsync(MediaSegmentType type, IEnumerable<Episode> series, CancellationToken cancellationToken)
    {
        var episodes = series
            .OrderBy(episode => episode.ParentIndexNumber)
            .ThenBy(episode => episode.IndexNumber)
            .Select(episode => new Part(episode, type, GetCachePath(episode, type)))
            .ToList();
        if (episodes.Count <= RecurringPassages.Peers || episodes.TrueForAll(episode => !episode.IsNew))
        {
            return;
        }

        for (var i = 0; i < episodes.Count; i++)
        {
            var from = Math.Max(0, i - Neighbours);
            var around = episodes.GetRange(from, Math.Min(episodes.Count, i + Neighbours + 1) - from);
            if (around.TrueForAll(episode => !episode.IsNew))
            {
                continue;
            }

            foreach (var episode in around)
            {
                episode.Words ??= await ReadAsync(episode, cancellationToken).ConfigureAwait(false);
            }

            if (!episodes[i].IsOutOfReach)
            {
                await CompareAsync(episodes[i], around, cancellationToken).ConfigureAwait(false);
            }

            // The first of them is no neighbour of the next one. What was read is kept once it was compared, so
            // that a stop in between loses nothing.
            if (from + Neighbours == i || i == episodes.Count - 1)
            {
                foreach (var done in i == episodes.Count - 1 ? around : [around[0]])
                {
                    Keep(done);
                }
            }
        }
    }

    private async Task CompareAsync(Part episode, List<Part> around, CancellationToken cancellationToken)
    {
        var passages = RecurringPassages.Find(
            episode.Words!,
            around.Where(other => other != episode).Select(other => other.Words!),
            Shortest);

        // With two passages, one may be a summary of what happened before: which one is the intro is a guess.
        (long Start, long End)? times = passages is [var (start, end)] && end - start <= Longest
            ? (episode.StartOf(start).Ticks, episode.EndOf(end).Ticks)
            : null;
        if (times is { } found)
        {
            logger.LogInformation(
                "Found the {Type} of {Episode}: {Start} to {End}",
                episode.Type,
                episode.Item.Path,
                TimeSpan.FromTicks(found.Start),
                TimeSpan.FromTicks(found.End));
        }

        await segments.SetSegmentAsync(episode.Item.Id, episode.Type, MediaSegmentOrigin.Detected, times, cancellationToken).ConfigureAwait(false);
    }

    private async Task<uint[]> ReadAsync(Part episode, CancellationToken cancellationToken)
    {
        if (!episode.IsNew)
        {
            return MemoryMarshal.Cast<byte, uint>(await File.ReadAllBytesAsync(episode.CachePath, cancellationToken).ConfigureAwait(false)).ToArray();
        }

        var path = episode.Item.Path;
        var output = Path.Combine(paths.TempDirectory, Guid.NewGuid() + ".pcm");
        Directory.CreateDirectory(paths.TempDirectory);
        try
        {
            var input = mediaEncoder.GetInputPathArgument(path, new MediaSourceInfo { Path = path });
            var result = await ffmpeg.RunFileAsync(
                FfmpegCommand.FromArgumentLine(
                    mediaEncoder.EncoderPath,
                    string.Create(CultureInfo.InvariantCulture, $"-y -v error -threads 1 -ss {episode.Start.TotalSeconds:F3} -t {episode.Length.TotalSeconds:F0} -i {input} -map 0:a:0 -ac 1 -ar {AudioFingerprint.SampleRate} -f s16le \"{output}\"")),
                _longestRead,
                cancellationToken).ConfigureAwait(false);
            if (result.ExitCode == 0)
            {
                return AudioFingerprint.Compute(await File.ReadAllBytesAsync(output, cancellationToken).ConfigureAwait(false));
            }

            // A drive that is away or too slow today says nothing about the file.
            episode.IsOutOfReach = result.TimedOut || !File.Exists(path);
            logger.LogWarning("Could not listen to {Path}: {Error}", path, result.StandardError);
        }
        finally
        {
            File.Delete(output);
        }

        // Nothing in common with any other.
        return [];
    }

    private void Keep(Part episode)
    {
        if (episode is { IsNew: true, IsOutOfReach: false })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(episode.CachePath)!);
            var unfinished = episode.CachePath + ".tmp";
            File.WriteAllBytes(unfinished, MemoryMarshal.AsBytes(episode.Words.AsSpan()));
            File.Move(unfinished, episode.CachePath, overwrite: true);
            episode.IsNew = false;
        }

        episode.Words = null;
    }

    /// <summary>The name changes with the file and with the way it is looked at.</summary>
    private string GetCachePath(Episode episode, MediaSegmentType type)
        => Path.Combine(
            paths.CachePath,
            "segments",
            string.Create(CultureInfo.InvariantCulture, $"{episode.Id:N}-{episode.DateModified.Ticks:x}-{episode.Size:x}-{type}-{Version}"));

    /// <summary>
    /// Whether it was never looked at. What was is marked as in use: the cache drops the rest after a month. That
    /// includes the files that could not be decoded, which get another chance.
    /// </summary>
    private static bool IsNew(string cachePath)
    {
        var file = new FileInfo(cachePath);
        if (file.Exists && file.Length > 0 && file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-7))
        {
            file.LastWriteTimeUtc = DateTime.UtcNow;
        }

        return !file.Exists;
    }

    /// <summary>The beginning of an episode, where its intro is, or its end, where its credits are.</summary>
    private sealed class Part(Episode item, MediaSegmentType type, string cachePath)
    {
        public Episode Item { get; } = item;

        public MediaSegmentType Type { get; } = type;

        public TimeSpan Length { get; } = TimeSpan.FromTicks(Math.Min(_longestPart.Ticks, item.RunTimeTicks!.Value / 3));

        public TimeSpan Start => Type == MediaSegmentType.Intro ? TimeSpan.Zero : TimeSpan.FromTicks(Item.RunTimeTicks!.Value) - Length;

        public string CachePath { get; } = cachePath;

        public bool IsNew { get; set; } = IsNew(cachePath);

        /// <summary>Gets or sets a value indicating whether it could not be read this time.</summary>
        public bool IsOutOfReach { get; set; }

        public uint[]? Words { get; set; }

        /// <summary>The time in the episode. The first word is about the first second.</summary>
        public TimeSpan StartOf(int word)
            => Start + (word <= AudioFingerprint.WordsPerSecond ? TimeSpan.Zero : AudioFingerprint.TimeOf(word));

        /// <summary>
        /// The time in the episode, a little early: too much of the music is better than a missing word after it.
        /// After the credits there may be nothing.
        /// </summary>
        public TimeSpan EndOf(int word)
            => Type == MediaSegmentType.Outro && word >= Words!.Length - AudioFingerprint.WordsPerSecond
                ? Start + Length
                : Start + AudioFingerprint.TimeOf(word) - _margin;
    }
}
