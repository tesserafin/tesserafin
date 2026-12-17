#nullable disable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Tesserafin.Model.Dlna;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// Selects the streams of a job and maps them among the FFmpeg inputs.
/// </summary>
public static class StreamMapping
{
    /// <summary>
    /// Renders the <c>-map</c> arguments that pick the job's video, audio and subtitle streams
    /// among the FFmpeg inputs.
    /// </summary>
    /// <param name="state">The encoding job.</param>
    /// <returns>The arguments.</returns>
    public static string Map(EncodingJobInfo state)
    {
        // If we don't have known media info
        // If input is video, use -sn to drop subtitles
        // Otherwise just return empty
        if (state.VideoStream is null && state.AudioStream is null)
        {
            return state.IsInputVideo ? "-sn" : string.Empty;
        }

        // We have media info, but we don't know the stream index
        if (state.VideoStream is not null && state.VideoStream.Index == -1)
        {
            return "-sn";
        }

        // We have media info, but we don't know the stream index
        if (state.AudioStream is not null && state.AudioStream.Index == -1)
        {
            return state.IsInputVideo ? "-sn" : string.Empty;
        }

        var args = string.Empty;

        if (state.VideoStream is not null)
        {
            int videoStreamIndex = FindInputIndex(state.MediaSource.MediaStreams, state.VideoStream);

            args += string.Format(
                CultureInfo.InvariantCulture,
                "-map 0:{0}",
                videoStreamIndex);
        }
        else
        {
            // No known video stream
            args += "-vn";
        }

        if (state.AudioStream is not null)
        {
            int audioStreamIndex = FindInputIndex(state.MediaSource.MediaStreams, state.AudioStream);
            if (state.AudioStream.IsExternal)
            {
                bool hasExternalSubAsInput = EncodingHelper.NeedsExternalSubtitleMuxing(state);
                int externalAudioMapIndex = hasExternalSubAsInput ? 2 : 1;

                args += string.Format(
                    CultureInfo.InvariantCulture,
                    " -map {0}:{1}",
                    externalAudioMapIndex,
                    audioStreamIndex);
            }
            else
            {
                args += string.Format(
                    CultureInfo.InvariantCulture,
                    " -map 0:{0}",
                    audioStreamIndex);
            }
        }
        else
        {
            args += " -map -0:a";
        }

        var subtitleMethod = state.SubtitleDeliveryMethod;
        if (state.SubtitleStream is null || subtitleMethod == SubtitleDeliveryMethod.Hls)
        {
            args += " -map -0:s";
        }
        else if (subtitleMethod == SubtitleDeliveryMethod.Embed)
        {
            if (state.SubtitleStream.IsExternal)
            {
                // External subtitle file is added as second FFmpeg input.
                // For single-stream files (SRT/ASS/VTT) the in-file index is always 0.
                // For multi-stream containers (MKS) we count how many streams from
                // the same file appear before the selected one.
                var inFileIndex = state.MediaSource.MediaStreams
                    .Where(s => string.Equals(s.Path, state.SubtitleStream.Path, StringComparison.Ordinal))
                    .TakeWhile(s => s.Index != state.SubtitleStream.Index)
                    .Count();

                args += string.Format(
                    CultureInfo.InvariantCulture,
                    " -map 1:{0}",
                    inFileIndex);
            }
            else
            {
                int subtitleStreamIndex = FindInputIndex(state.MediaSource.MediaStreams, state.SubtitleStream);

                args += string.Format(
                    CultureInfo.InvariantCulture,
                    " -map 0:{0}",
                    subtitleStreamIndex);
            }
        }
        else if (state.SubtitleStream.IsExternal && !state.SubtitleStream.IsTextSubtitleStream)
        {
            int externalSubtitleStreamIndex = FindInputIndex(state.MediaSource.MediaStreams, state.SubtitleStream);

            args += string.Format(
                CultureInfo.InvariantCulture,
                " -map 1:{0} -sn",
                externalSubtitleStreamIndex);
        }

        return args;
    }

    /// <summary>
    /// Unmaps the source video stream when a complex filtergraph produces the output video.
    /// </summary>
    /// <param name="state">The encoding job.</param>
    /// <param name="videoProcessFilters">The rendered video filters.</param>
    /// <returns>The argument with a trailing space, or an empty string.</returns>
    public static string UnmapFilteredVideo(EncodingJobInfo state, string videoProcessFilters)
    {
        string args = string.Empty;

        // http://ffmpeg.org/ffmpeg-all.html#toc-Complex-filtergraphs-1
        if (state.VideoStream is not null && videoProcessFilters.Contains("-filter_complex", StringComparison.Ordinal))
        {
            int videoStreamIndex = FindInputIndex(state.MediaSource.MediaStreams, state.VideoStream);

            args += string.Format(
                CultureInfo.InvariantCulture,
                "-map -0:{0} ",
                videoStreamIndex);
        }

        return args;
    }

    /// <summary>
    /// Determines which stream will be used for playback.
    /// </summary>
    /// <param name="allStream">The media source's streams.</param>
    /// <param name="desiredIndex">The requested stream index, if any.</param>
    /// <param name="type">The stream type.</param>
    /// <param name="returnFirstIfNoIndex">Whether to fall back to the first stream of the type.</param>
    /// <returns>The stream, or <c>null</c>.</returns>
    public static MediaStream Select(IEnumerable<MediaStream> allStream, int? desiredIndex, MediaStreamType type, bool returnFirstIfNoIndex = true)
    {
        var streams = allStream.Where(s => s.Type == type).OrderBy(i => i.Index).ToList();

        if (desiredIndex.HasValue)
        {
            var stream = streams.FirstOrDefault(s => s.Index == desiredIndex.Value);

            if (stream is not null)
            {
                return stream;
            }
        }

        if (returnFirstIfNoIndex && type == MediaStreamType.Audio)
        {
            return streams.FirstOrDefault(i => i.Channels.HasValue && i.Channels.Value > 0) ??
                   streams.FirstOrDefault();
        }

        // Just return the first one
        return returnFirstIfNoIndex ? streams.FirstOrDefault() : null;
    }

    /// <summary>
    /// Finds a stream's index within the FFmpeg input that holds it: streams of other files
    /// (external audio or subtitles) are not counted.
    /// </summary>
    /// <param name="mediaStreams">The media source's streams.</param>
    /// <param name="streamToFind">The stream.</param>
    /// <returns>The index, or -1.</returns>
    public static int FindInputIndex(IReadOnlyList<MediaStream> mediaStreams, MediaStream streamToFind)
    {
        var index = 0;
        var length = mediaStreams.Count;

        for (var i = 0; i < length; i++)
        {
            var currentMediaStream = mediaStreams[i];
            if (currentMediaStream == streamToFind)
            {
                return index;
            }

            if (string.Equals(currentMediaStream.Path, streamToFind.Path, StringComparison.Ordinal))
            {
                index++;
            }
        }

        return -1;
    }
}
