using System;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Playback.Decision;

namespace Tesserafin.MediaEncoding.Playback;

/// <summary>
/// What the playback engine reads of a media source.
/// </summary>
internal static class MediaSourceSnapshots
{
    /// <summary>
    /// Copies out of a media source what the engine decides on.
    /// </summary>
    /// <param name="source">The media source.</param>
    /// <returns>The source as the engine reads it.</returns>
    public static MediaSourceSnapshot ToSnapshot(this MediaSourceInfo source)
        => new(
            MediaSourceId: source.Id ?? string.Empty,
            Container: source.Container ?? string.Empty,
            Protocol: source.Protocol.ToString().ToLowerInvariant(),
            Bitrate: source.Bitrate,
            RunTimeTicks: source.RunTimeTicks,
            VideoStreams: [.. StreamsOf(source, MediaStreamType.Video).Select(ToVideo)],
            AudioStreams: [.. StreamsOf(source, MediaStreamType.Audio).Select(ToAudio)],
            SubtitleStreams: [.. StreamsOf(source, MediaStreamType.Subtitle).Select(ToSubtitle)],
            SupportsDirectPlay: source.SupportsDirectPlay,
            SupportsDirectStream: source.SupportsDirectStream,
            SupportsTranscoding: source.SupportsTranscoding);

    private static IEnumerable<MediaStream> StreamsOf(MediaSourceInfo source, MediaStreamType type)
        => (source.MediaStreams ?? []).Where(stream => stream.Type == type);

    private static VideoStreamSnapshot ToVideo(MediaStream stream)
        => new(
            Index: stream.Index,
            Codec: stream.Codec ?? string.Empty,
            Profile: stream.Profile,
            Level: stream.Level,
            Width: stream.Width,
            Height: stream.Height,
            BitDepth: stream.BitDepth,
            VideoRange: stream.VideoRangeType.ToString(),
            Framerate: stream.RealFrameRate ?? stream.AverageFrameRate,
            Bitrate: stream.BitRate,
            IsAnamorphic: stream.IsAnamorphic ?? false,
            IsInterlaced: stream.IsInterlaced);

    private static AudioStreamSnapshot ToAudio(MediaStream stream)
        => new(
            Index: stream.Index,
            Codec: stream.Codec ?? string.Empty,
            Channels: stream.Channels,
            SampleRate: stream.SampleRate,
            BitDepth: stream.BitDepth,
            Bitrate: stream.BitRate,
            Language: stream.Language,
            IsDefault: stream.IsDefault);

    /// <summary>
    /// FFmpeg names the codec <c>webvtt</c>, clients declare the format as <c>vtt</c>, and the engine
    /// compares the two names.
    /// </summary>
    private static SubtitleStreamSnapshot ToSubtitle(MediaStream stream)
        => new(
            Index: stream.Index,
            Format: string.Equals(stream.Codec, "webvtt", StringComparison.OrdinalIgnoreCase) ? "vtt" : stream.Codec ?? string.Empty,
            IsExternal: stream.IsExternal,
            IsForced: stream.IsForced,
            IsDefault: stream.IsDefault,
            Language: stream.Language);
}
