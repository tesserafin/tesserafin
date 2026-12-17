using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Streaming;
using Tesserafin.Data.Enums;
using Tesserafin.Extensions;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dlna;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// Assembles the complete FFmpeg command of an HLS, progressive video or progressive audio job:
/// input, stream mapping, codec arguments and muxer options, in the order FFmpeg reads them.
/// The per-stream decisions (encoder, quality, filters, input devices) stay in
/// <see cref="EncodingHelper"/>; this class only places their results in a command.
/// </summary>
public sealed class FfmpegCommandAssembler
{
    private static readonly Version _minFFmpegFlacInMp4 = new(6, 0);
    private static readonly Version _minFFmpegX265BframeInFmp4 = new(7, 0, 1);
    private static readonly Version _minFFmpegHlsSegmentOptions = new(5, 0);

    private static readonly HashSet<string> _mp4ContainerNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp4",
        "m4a",
        "m4p",
        "m4b",
        "m4r",
        "m4v",
    };

    private readonly EncodingHelper _encodingHelper;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly ILogger<FfmpegCommandAssembler> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="FfmpegCommandAssembler"/> class.
    /// </summary>
    /// <param name="encodingHelper">The per-stream argument decisions.</param>
    /// <param name="mediaEncoder">The FFmpeg binary and its version.</param>
    /// <param name="logger">The logger.</param>
    public FfmpegCommandAssembler(EncodingHelper encodingHelper, IMediaEncoder mediaEncoder, ILogger<FfmpegCommandAssembler> logger)
    {
        _encodingHelper = encodingHelper;
        _mediaEncoder = mediaEncoder;
        _logger = logger;
    }

    /// <summary>
    /// Builds the command that writes an HLS playlist and its segments.
    /// </summary>
    /// <param name="state">The stream state.</param>
    /// <param name="encodingOptions">The encoding options.</param>
    /// <param name="outputPath">The playlist path; segments are written next to it.</param>
    /// <param name="isEventPlaylist">Whether the playlist is EVENT (live) or VOD.</param>
    /// <param name="startNumber">The first segment number.</param>
    /// <returns>The command.</returns>
    public FfmpegCommand BuildHls(StreamState state, EncodingOptions encodingOptions, string outputPath, bool isEventPlaylist, int startNumber)
    {
        var mapArgs = state.IsOutputVideo ? _encodingHelper.GetMapArgs(state) : string.Empty;

        var directory = Path.GetDirectoryName(outputPath) ?? throw new ArgumentException($"Provided path ({outputPath}) is not valid.", nameof(outputPath));
        var outputFileNameWithoutExtension = Path.GetFileNameWithoutExtension(outputPath);
        var outputPrefix = Path.Combine(directory, outputFileNameWithoutExtension);
        var outputExtension = EncodingHelper.GetSegmentFileExtension(state.Request.SegmentContainer);
        var outputTsArg = outputPrefix + "%d" + outputExtension;

        string segmentFormat;
        var segmentContainer = outputExtension.TrimStart('.');
        var inputModifier = _encodingHelper.GetInputModifier(state, encodingOptions, segmentContainer);
        var hlsArguments = $"-hls_playlist_type {(isEventPlaylist ? "event" : "vod")} -hls_list_size 0";

        if (string.Equals(segmentContainer, "ts", StringComparison.OrdinalIgnoreCase))
        {
            segmentFormat = "mpegts";
        }
        else if (string.Equals(segmentContainer, "mp4", StringComparison.OrdinalIgnoreCase))
        {
            var outputFmp4HeaderArg = OperatingSystem.IsWindows() switch
            {
                // on Windows, the path of fmp4 header file needs to be configured
                true => " -hls_fmp4_init_filename \"" + outputPrefix + "-1" + outputExtension + "\"",
                // on Linux/Unix, ffmpeg generate fmp4 header file to m3u8 output folder
                false => " -hls_fmp4_init_filename \"" + outputFileNameWithoutExtension + "-1" + outputExtension + "\""
            };

            var useLegacySegmentOption = _mediaEncoder.EncoderVersion < _minFFmpegHlsSegmentOptions;

            if (state.VideoStream is not null && state.IsOutputVideo)
            {
                // fMP4 needs this flag to write the audio packet DTS/PTS including the initial delay into MOOF::TRAF::TFDT
                hlsArguments += $" {(useLegacySegmentOption ? "-hls_ts_options" : "-hls_segment_options")} movflags=+frag_discont";
            }

            segmentFormat = "fmp4" + outputFmp4HeaderArg;
        }
        else
        {
            _logger.LogError("Invalid HLS segment container: {SegmentContainer}, default to mpegts", segmentContainer);
            segmentFormat = "mpegts";
        }

        var maxMuxingQueueSize = encodingOptions.MaxMuxingQueueSize > 128
            ? encodingOptions.MaxMuxingQueueSize.ToString(CultureInfo.InvariantCulture)
            : "128";

        var baseUrlParam = string.Empty;
        if (isEventPlaylist)
        {
            baseUrlParam = string.Format(
                CultureInfo.InvariantCulture,
                " -hls_base_url \"hls/{0}/\"",
                Path.GetFileNameWithoutExtension(outputPath));
        }

        var (input, videoCodec) = _encodingHelper.BuildInput(state, encodingOptions, segmentContainer);
        var threads = EncodingHelper.GetNumberOfThreads(state, encodingOptions, videoCodec);
        var arguments = string.Format(
            CultureInfo.InvariantCulture,
            "{0} {1} -map_metadata -1 -map_chapters -1 -threads {2} {3} {4} {5} -copyts -avoid_negative_ts disabled -max_muxing_queue_size {6} -f hls -max_delay 5000000 -hls_time {7} -hls_segment_type {8} -start_number {9}{10} -hls_segment_filename \"{11}\" {12} -y \"{13}\"",
            inputModifier,
            input.ArgumentLine,
            threads,
            mapArgs,
            GetHlsVideoArguments(state, encodingOptions, startNumber, isEventPlaylist, segmentContainer, videoCodec),
            GetHlsAudioArguments(state, encodingOptions),
            maxMuxingQueueSize,
            state.SegmentLength.ToString(CultureInfo.InvariantCulture),
            segmentFormat,
            startNumber.ToString(CultureInfo.InvariantCulture),
            baseUrlParam,
            EscapeQuotes(outputTsArg),
            hlsArguments,
            EscapeQuotes(outputPath)).Trim();
        return FfmpegCommand.FromArgumentLine(_mediaEncoder.EncoderPath, arguments, input.EnvironmentVariables);
    }

    /// <summary>
    /// Builds the command of a progressive video job, written to <see cref="EncodingJobInfo.OutputFilePath"/>.
    /// </summary>
    /// <param name="state">The encoding job.</param>
    /// <param name="encodingOptions">The encoding options.</param>
    /// <returns>The command.</returns>
    public FfmpegCommand BuildProgressiveVideo(EncodingJobInfo state, EncodingOptions encodingOptions)
    {
        var format = string.Empty;
        var outputPath = state.OutputFilePath;

        if (Path.GetExtension(outputPath.AsSpan()).Equals(".mp4", StringComparison.OrdinalIgnoreCase)
            && state.BaseRequest.Context == EncodingContext.Streaming)
        {
            // Comparison: https://github.com/jansmolders86/mediacenterjs/blob/master/lib/transcoding/desktop.js
            format = " -f mp4 -movflags frag_keyframe+empty_moov+delay_moov";
        }

        var inputModifier = _encodingHelper.GetInputModifier(state, encodingOptions, null);
        var (input, videoCodec) = _encodingHelper.BuildInput(state, encodingOptions, null);
        var threads = EncodingHelper.GetNumberOfThreads(state, encodingOptions, videoCodec);
        var arguments = string.Format(
            CultureInfo.InvariantCulture,
            "{0} {1} {2} {3} -map_metadata -1 -map_chapters -1 -threads {4} {5}{6}{7} -y \"{8}\"",
            inputModifier,
            input.ArgumentLine,
            _encodingHelper.GetMapArgs(state),
            GetProgressiveVideoArguments(state, encodingOptions, videoCodec),
            threads,
            GetProgressiveVideoAudioArguments(state, encodingOptions),
            GetSubtitleEmbedArguments(state),
            format,
            outputPath).Trim();
        return FfmpegCommand.FromArgumentLine(_mediaEncoder.EncoderPath, arguments, input.EnvironmentVariables);
    }

    /// <summary>
    /// Builds the command of a progressive audio job.
    /// </summary>
    /// <param name="state">The encoding job.</param>
    /// <param name="encodingOptions">The encoding options.</param>
    /// <param name="outputPath">The output file.</param>
    /// <returns>The command.</returns>
    public FfmpegCommand BuildProgressiveAudio(EncodingJobInfo state, EncodingOptions encodingOptions, string outputPath)
    {
        var audioTranscodeParams = new List<string>();

        var bitrate = state.OutputAudioBitrate;
        var channels = state.OutputAudioChannels;
        var outputCodec = state.OutputAudioCodec;
        var audioEncoder = _encodingHelper.GetAudioEncoder(state);

        if (bitrate.HasValue && !EncodingHelper.LosslessAudioCodecs.Contains(outputCodec, StringComparison.OrdinalIgnoreCase))
        {
            var vbrParam = _encodingHelper.GetAudioVbrModeParam(audioEncoder, bitrate.Value, channels ?? 2);
            if (encodingOptions.EnableAudioVbr && state.EnableAudioVbrEncoding && vbrParam is not null)
            {
                audioTranscodeParams.Add(vbrParam);
            }
            else
            {
                audioTranscodeParams.Add("-ab " + bitrate.Value.ToString(CultureInfo.InvariantCulture));
            }
        }

        if (channels.HasValue)
        {
            audioTranscodeParams.Add("-ac " + channels.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrEmpty(outputCodec))
        {
            audioTranscodeParams.Add("-acodec " + audioEncoder);
        }

        if (audioEncoder.StartsWith("pcm_", StringComparison.Ordinal))
        {
            audioTranscodeParams.Add(string.Concat("-f ", audioEncoder.AsSpan(4)));
            audioTranscodeParams.Add("-ar " + state.BaseRequest.AudioBitRate);
        }

        var sampleRate = state.OutputAudioSampleRate;
        if (sampleRate.HasValue)
        {
            var sampleRateValue = sampleRate.Value;
            if (string.Equals(outputCodec, "opus", StringComparison.OrdinalIgnoreCase))
            {
                // opus only supports specific sampling rates
                sampleRateValue = sampleRate.Value switch
                {
                    <= 8000 => 8000,
                    <= 12000 => 12000,
                    <= 16000 => 16000,
                    <= 24000 => 24000,
                    _ => 48000
                };
            }

            audioTranscodeParams.Add("-ar " + sampleRateValue.ToString(CultureInfo.InvariantCulture));
        }

        // The same movflags as the progressive video command: see #9248 and the associated PR.
        if (_mp4ContainerNames.Contains(state.OutputContainer))
        {
            audioTranscodeParams.Add("-movflags empty_moov+delay_moov");
        }

        var threads = EncodingHelper.GetNumberOfThreads(state, encodingOptions, null);
        var inputModifier = _encodingHelper.GetInputModifier(state, encodingOptions, null);
        var (input, _) = _encodingHelper.BuildInput(state, encodingOptions, null);
        var arguments = string.Format(
            CultureInfo.InvariantCulture,
            "{0} {1} -threads {2} -vn {3} -id3v2_version 3 -write_id3v1 1 -y \"{4}\"",
            inputModifier,
            input.ArgumentLine,
            threads,
            string.Join(' ', audioTranscodeParams),
            outputPath).Trim();
        return FfmpegCommand.FromArgumentLine(_mediaEncoder.EncoderPath, arguments, input.EnvironmentVariables);
    }

    /// <summary>
    /// The video codec arguments of a progressive job.
    /// </summary>
    /// <param name="state">The encoding job.</param>
    /// <param name="encodingOptions">The encoding options.</param>
    /// <param name="videoCodec">The video encoder selected when planning input devices.</param>
    /// <returns>The arguments.</returns>
    internal string GetProgressiveVideoArguments(EncodingJobInfo state, EncodingOptions encodingOptions, string videoCodec)
    {
        var args = "-codec:v:0 " + videoCodec;

        if (state.BaseRequest.EnableMpegtsM2TsMode)
        {
            args += " -mpegts_m2ts_mode 1";
        }

        if (EncodingHelper.IsCopyCodec(videoCodec))
        {
            if (state.VideoStream is not null
                && string.Equals(state.OutputContainer, "ts", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(state.VideoStream.NalLengthSize, "0", StringComparison.OrdinalIgnoreCase))
            {
                string bitStreamArgs = _encodingHelper.GetBitStreamArgs(state, MediaStreamType.Video);
                if (!string.IsNullOrEmpty(bitStreamArgs))
                {
                    args += " " + bitStreamArgs;
                }
            }

            if (state.RunTimeTicks.HasValue && state.BaseRequest.CopyTimestamps)
            {
                args += " -copyts -avoid_negative_ts disabled -start_at_zero";
            }

            if (!state.RunTimeTicks.HasValue)
            {
                args += " -fflags +genpts";
            }
        }
        else
        {
            args += " -force_key_frames \"expr:gte(t,n_forced*5)\"";

            // video processing filters.
            var videoProcessParam = _encodingHelper.GetVideoProcessingFilterParam(state, encodingOptions, videoCodec);

            var negativeMapArgs = _encodingHelper.GetNegativeMapArgsByFilters(state, videoProcessParam);

            args = negativeMapArgs + args + videoProcessParam;

            var hasCopyTs = videoProcessParam.Contains("copyts", StringComparison.OrdinalIgnoreCase);

            if (state.RunTimeTicks.HasValue && state.BaseRequest.CopyTimestamps)
            {
                if (!hasCopyTs)
                {
                    args += " -copyts";
                }

                args += " -avoid_negative_ts disabled";

                if (!(state.SubtitleStream is not null && state.SubtitleStream.IsExternal && !state.SubtitleStream.IsTextSubtitleStream))
                {
                    args += " -start_at_zero";
                }
            }

            var qualityParam = _encodingHelper.GetVideoQualityParam(state, videoCodec, encodingOptions);

            if (!string.IsNullOrEmpty(qualityParam))
            {
                args += " " + qualityParam.Trim();
            }
        }

        if (!string.IsNullOrEmpty(state.OutputVideoSync))
        {
            args += EncodingHelper.GetVideoSyncOption(state.OutputVideoSync, _mediaEncoder.EncoderVersion);
        }

        args += GetOutputFFlags(state);

        return args;
    }

    private static string GetOutputFFlags(EncodingJobInfo state)
        => state.GenPtsOutput ? " -fflags +genpts" : string.Empty;

    private static string GetSubtitleEmbedArguments(EncodingJobInfo state)
    {
        if (state.SubtitleStream is null || state.SubtitleDeliveryMethod != SubtitleDeliveryMethod.Embed)
        {
            return string.Empty;
        }

        var format = state.SupportedSubtitleCodecs.FirstOrDefault();
        string codec;

        if (string.IsNullOrEmpty(format) || string.Equals(format, state.SubtitleStream.Codec, StringComparison.OrdinalIgnoreCase))
        {
            codec = "copy";
        }
        else
        {
            codec = format;
        }

        return " -codec:s:0 " + codec + " -disposition:s:0 default";
    }

    // Quotes are valid path characters on Linux: escape them inside a quoted argument.
    private static string EscapeQuotes(string path)
        => path.Replace("\"", "\\\"", StringComparison.Ordinal);

    private string GetProgressiveVideoAudioArguments(EncodingJobInfo state, EncodingOptions encodingOptions)
    {
        // If the video doesn't have an audio stream, return a default.
        if (state.AudioStream is null && state.VideoStream is not null)
        {
            return string.Empty;
        }

        // Get the output codec name
        var codec = _encodingHelper.GetAudioEncoder(state);

        var args = "-codec:a:0 " + codec;

        if (EncodingHelper.IsCopyCodec(codec))
        {
            return args;
        }

        var channels = state.OutputAudioChannels;

        var useDownMixAlgorithm = state.AudioStream is not null
                                  && DownMixAlgorithmsHelper.AlgorithmFilterStrings.ContainsKey((encodingOptions.DownMixStereoAlgorithm, DownMixAlgorithmsHelper.InferChannelLayout(state.AudioStream)));

        if (channels.HasValue && !useDownMixAlgorithm)
        {
            args += " -ac " + channels.Value;
        }

        var bitrate = state.OutputAudioBitrate;
        if (bitrate.HasValue && !EncodingHelper.LosslessAudioCodecs.Contains(codec, StringComparison.OrdinalIgnoreCase))
        {
            var vbrParam = _encodingHelper.GetAudioVbrModeParam(codec, bitrate.Value, channels ?? 2);
            if (encodingOptions.EnableAudioVbr && state.EnableAudioVbrEncoding && vbrParam is not null)
            {
                args += vbrParam;
            }
            else
            {
                args += " -ab " + bitrate.Value.ToString(CultureInfo.InvariantCulture);
            }
        }

        if (state.OutputAudioSampleRate.HasValue)
        {
            args += " -ar " + state.OutputAudioSampleRate.Value.ToString(CultureInfo.InvariantCulture);
        }

        args += _encodingHelper.GetAudioFilterParam(state, encodingOptions);

        return args;
    }

    private string GetHlsAudioArguments(StreamState state, EncodingOptions encodingOptions)
    {
        if (state.AudioStream is null)
        {
            return string.Empty;
        }

        var audioCodec = _encodingHelper.GetAudioEncoder(state);
        var bitStreamArgs = _encodingHelper.GetAudioBitStreamArguments(state, state.Request.SegmentContainer, state.MediaSource.Container);

        // opus, dts, truehd and flac (in FFmpeg 5 and older) are experimental in mp4 muxer
        var strictArgs = string.Empty;
        var actualOutputAudioCodec = state.ActualOutputAudioCodec;
        if (string.Equals(actualOutputAudioCodec, "opus", StringComparison.OrdinalIgnoreCase)
            || string.Equals(actualOutputAudioCodec, "dts", StringComparison.OrdinalIgnoreCase)
            || string.Equals(actualOutputAudioCodec, "truehd", StringComparison.OrdinalIgnoreCase)
            || (string.Equals(actualOutputAudioCodec, "flac", StringComparison.OrdinalIgnoreCase)
                && _mediaEncoder.EncoderVersion < _minFFmpegFlacInMp4))
        {
            strictArgs = " -strict -2";
        }

        if (!state.IsOutputVideo)
        {
            // -vn to drop any video streams
            var audioTranscodeParams = "-vn";

            if (EncodingHelper.IsCopyCodec(audioCodec))
            {
                return audioTranscodeParams + " -acodec copy" + bitStreamArgs + strictArgs;
            }

            audioTranscodeParams += " -acodec " + audioCodec + bitStreamArgs + strictArgs;

            var audioBitrate = state.OutputAudioBitrate;
            var audioChannels = state.OutputAudioChannels;

            if (audioBitrate.HasValue && !EncodingHelper.LosslessAudioCodecs.Contains(state.ActualOutputAudioCodec, StringComparison.OrdinalIgnoreCase))
            {
                var vbrParam = _encodingHelper.GetAudioVbrModeParam(audioCodec, audioBitrate.Value, audioChannels ?? 2);
                if (encodingOptions.EnableAudioVbr && state.EnableAudioVbrEncoding && vbrParam is not null)
                {
                    audioTranscodeParams += vbrParam;
                }
                else
                {
                    audioTranscodeParams += " -ab " + audioBitrate.Value.ToString(CultureInfo.InvariantCulture);
                }
            }

            if (audioChannels.HasValue)
            {
                audioTranscodeParams += " -ac " + audioChannels.Value.ToString(CultureInfo.InvariantCulture);
            }

            if (state.OutputAudioSampleRate.HasValue)
            {
                audioTranscodeParams += " -ar " + state.OutputAudioSampleRate.Value.ToString(CultureInfo.InvariantCulture);
            }

            return audioTranscodeParams;
        }

        if (EncodingHelper.IsCopyCodec(audioCodec))
        {
            return "-codec:a:0 copy" + bitStreamArgs + strictArgs;
        }

        var args = "-codec:a:0 " + audioCodec + bitStreamArgs + strictArgs;

        var channels = state.OutputAudioChannels;

        var useDownMixAlgorithm = DownMixAlgorithmsHelper.AlgorithmFilterStrings.ContainsKey((encodingOptions.DownMixStereoAlgorithm, DownMixAlgorithmsHelper.InferChannelLayout(state.AudioStream)));

        if (channels.HasValue
            && (channels.Value != 2
                || (state.AudioStream?.Channels is not null && !useDownMixAlgorithm)))
        {
            args += " -ac " + channels.Value;
        }

        var bitrate = state.OutputAudioBitrate;
        if (bitrate.HasValue && !EncodingHelper.LosslessAudioCodecs.Contains(actualOutputAudioCodec, StringComparison.OrdinalIgnoreCase))
        {
            var vbrParam = _encodingHelper.GetAudioVbrModeParam(audioCodec, bitrate.Value, channels ?? 2);
            if (encodingOptions.EnableAudioVbr && state.EnableAudioVbrEncoding && vbrParam is not null)
            {
                args += vbrParam;
            }
            else
            {
                args += " -ab " + bitrate.Value.ToString(CultureInfo.InvariantCulture);
            }
        }

        if (state.OutputAudioSampleRate.HasValue)
        {
            args += " -ar " + state.OutputAudioSampleRate.Value.ToString(CultureInfo.InvariantCulture);
        }
        else if (state.AudioStream?.CodecTag is not null && state.AudioStream.CodecTag.Equals("ac-4", StringComparison.Ordinal))
        {
            // ac-4 audio tends to have a super weird sample rate that will fail most encoders
            // force resample it to 48KHz
            args += " -ar 48000";
        }

        args += _encodingHelper.GetAudioFilterParam(state, encodingOptions);

        return args;
    }

    private string GetHlsVideoArguments(StreamState state, EncodingOptions encodingOptions, int startNumber, bool isEventPlaylist, string segmentContainer, string codec)
    {
        if (state.VideoStream is null || !state.IsOutputVideo)
        {
            return string.Empty;
        }

        var args = "-codec:v:0 " + codec;

        var isActualOutputVideoCodecAv1 = string.Equals(state.ActualOutputVideoCodec, "av1", StringComparison.OrdinalIgnoreCase);
        var isActualOutputVideoCodecHevc = string.Equals(state.ActualOutputVideoCodec, "h265", StringComparison.OrdinalIgnoreCase)
                                           || string.Equals(state.ActualOutputVideoCodec, "hevc", StringComparison.OrdinalIgnoreCase);

        if (isActualOutputVideoCodecHevc || isActualOutputVideoCodecAv1)
        {
            var requestedRange = state.GetRequestedRangeTypes(state.ActualOutputVideoCodec);
            // Clients reporting Dolby Vision capabilities with fallbacks may only support the fallback layer.
            // Only enable Dolby Vision remuxing if the client explicitly declares support for profiles without fallbacks.
            var clientSupportsDoVi = requestedRange.Contains(VideoRangeType.DOVI.ToString(), StringComparison.OrdinalIgnoreCase);
            var videoIsDoVi = EncodingHelper.IsDovi(state.VideoStream);

            if (EncodingHelper.IsCopyCodec(codec)
                && (videoIsDoVi && clientSupportsDoVi)
                && !_encodingHelper.IsDoviRemoved(state))
            {
                if (isActualOutputVideoCodecHevc)
                {
                    // Use hvc1 for 8.4. This is what Dolby uses for its official sample streams. Tagging with dvh1 would break some players with strict tag checking like Apple Safari.
                    var codecTag = state.VideoStream.VideoRangeType == VideoRangeType.DOVIWithHLG ? "hvc1" : "dvh1";
                    args += $" -tag:v:0 {codecTag} -strict -2";
                }
                else if (isActualOutputVideoCodecAv1)
                {
                    args += " -tag:v:0 dav1 -strict -2";
                }
            }
            else if (isActualOutputVideoCodecHevc)
            {
                // Prefer hvc1 to hev1
                args += " -tag:v:0 hvc1";
            }
        }

        // See if we can save come cpu cycles by avoiding encoding.
        if (EncodingHelper.IsCopyCodec(codec))
        {
            // If h264_mp4toannexb is ever added, do not use it for live tv.
            if (!string.Equals(state.VideoStream.NalLengthSize, "0", StringComparison.OrdinalIgnoreCase))
            {
                string bitStreamArgs = _encodingHelper.GetBitStreamArgs(state, MediaStreamType.Video);
                if (!string.IsNullOrEmpty(bitStreamArgs))
                {
                    args += " " + bitStreamArgs;
                }
            }

            args += " -start_at_zero";
        }
        else
        {
            args += _encodingHelper.GetVideoQualityParam(state, codec, encodingOptions);

            // Set the key frame params for video encoding to match the hls segment time.
            args += _encodingHelper.GetHlsVideoKeyFrameArguments(state, codec, state.SegmentLength, isEventPlaylist, startNumber);

            // Currently b-frames in libx265 breaks the FMP4-HLS playback on iOS, disable it for now.
            if (string.Equals(codec, "libx265", StringComparison.OrdinalIgnoreCase)
                && _mediaEncoder.EncoderVersion < _minFFmpegX265BframeInFmp4)
            {
                args += " -bf 0";
            }

            // video processing filters.
            var videoProcessParam = _encodingHelper.GetVideoProcessingFilterParam(state, encodingOptions, codec);

            var negativeMapArgs = _encodingHelper.GetNegativeMapArgsByFilters(state, videoProcessParam);

            args = negativeMapArgs + args + videoProcessParam;

            // -start_at_zero is necessary to use with -ss when seeking,
            // otherwise the target position cannot be determined.
            if (state.SubtitleStream is not null)
            {
                // Disable start_at_zero for external graphical subs
                if (!(state.SubtitleStream.IsExternal && !state.SubtitleStream.IsTextSubtitleStream))
                {
                    args += " -start_at_zero";
                }
            }
        }

        if (isEventPlaylist && string.Equals(segmentContainer, "ts", StringComparison.OrdinalIgnoreCase))
        {
            args += " -flags -global_header";
        }

        if (!string.IsNullOrEmpty(state.OutputVideoSync))
        {
            args += EncodingHelper.GetVideoSyncOption(state.OutputVideoSync, _mediaEncoder.EncoderVersion);
        }

        args += GetOutputFFlags(state);

        return args;
    }
}
