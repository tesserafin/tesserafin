#nullable disable

using System;
using System.Collections.Generic;
using System.Globalization;
using Tesserafin.Data.Enums;
using Tesserafin.Extensions;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// Chooses the audio encoder, channel count and bitrate of a job, and renders its FFmpeg audio
/// arguments: rate control, filters and bitstream filters.
/// </summary>
public static class AudioEncodingArguments
{
    /// <summary>
    /// Codecs that are encoded without a target bitrate.
    /// </summary>
    public static readonly string[] LosslessCodecs =
    [
        "alac",
        "ape",
        "flac",
        "mlp",
        "truehd",
        "wavpack"
    ];

    // The noise bitstream filter's drop= parameter requires FFmpeg 5.0.
    private static readonly Version _minFFmpegNoiseBsfDrop = new Version(5, 0);

    // Set max transcoding channels for encoders that can't handle more than a set amount of channels
    // AAC, FLAC, ALAC, libopus, libvorbis encoders all support at least 8 channels
    private static readonly Dictionary<string, int> _transcodeChannelLimits = new(StringComparer.OrdinalIgnoreCase)
    {
        { "libmp3lame", 2 },
        { "libfdk_aac", 6 },
        { "ac3", 6 },
        { "eac3", 6 },
        { "dca", 6 },
        { "mlp", 6 },
        { "truehd", 6 },
    };

    /// <summary>
    /// Infers the audio codec a client wants from the container it asked for.
    /// </summary>
    /// <param name="container">The requested container.</param>
    /// <returns>The codec.</returns>
    public static string InferCodec(string container)
    {
        if (string.IsNullOrWhiteSpace(container))
        {
            // this may not work, but if the client is that broken we cannot do anything better
            return "aac";
        }

        var inferredCodec = container.ToLowerInvariant();

        return inferredCodec switch
        {
            "ogg" or "oga" or "ogv" or "webm" or "webma" => "opus",
            "m4a" or "m4b" or "mp4" or "mov" or "mkv" or "mka" => "aac",
            "ts" or "avi" or "flv" or "f4v" or "swf" => "mp3",
            _ => inferredCodec
        };
    }

    /// <summary>
    /// Selects the FFmpeg encoder for the output audio codec.
    /// </summary>
    /// <param name="state">The encoding job.</param>
    /// <param name="mediaEncoder">The FFmpeg build, for the encoders it offers.</param>
    /// <returns>The encoder name, or <c>copy</c>.</returns>
    public static string SelectEncoder(EncodingJobInfo state, IMediaEncoder mediaEncoder)
    {
        var codec = state.OutputAudioCodec;

        if (!EncodingHelper.ContainerValidationRegex().IsMatch(codec))
        {
            codec = "aac";
        }

        if (string.Equals(codec, "aac", StringComparison.OrdinalIgnoreCase))
        {
            // Use Apple's aac encoder if available as it provides best audio quality
            if (mediaEncoder.SupportsEncoder("aac_at"))
            {
                return "aac_at";
            }

            // Use libfdk_aac for better audio quality if using custom build of FFmpeg which has fdk_aac support
            if (mediaEncoder.SupportsEncoder("libfdk_aac"))
            {
                return "libfdk_aac";
            }

            return "aac";
        }

        if (string.Equals(codec, "mp3", StringComparison.OrdinalIgnoreCase))
        {
            return "libmp3lame";
        }

        if (string.Equals(codec, "vorbis", StringComparison.OrdinalIgnoreCase))
        {
            return "libvorbis";
        }

        if (string.Equals(codec, "opus", StringComparison.OrdinalIgnoreCase))
        {
            return "libopus";
        }

        if (string.Equals(codec, "flac", StringComparison.OrdinalIgnoreCase))
        {
            return "flac";
        }

        if (string.Equals(codec, "dts", StringComparison.OrdinalIgnoreCase))
        {
            return "dca";
        }

        if (string.Equals(codec, "alac", StringComparison.OrdinalIgnoreCase))
        {
            // The ffmpeg upstream breaks the AudioToolbox ALAC encoder in version 6.1 but fixes it in version 7.0.
            // Since ALAC is lossless in quality and the AudioToolbox encoder is not faster,
            // its only benefit is a smaller file size.
            // To prevent problems, use the ffmpeg native encoder instead.
            return "alac";
        }

        return codec.ToLowerInvariant();
    }

    /// <summary>
    /// Gets the number of output audio channels.
    /// </summary>
    /// <param name="state">The encoding job.</param>
    /// <param name="audioStream">The source audio stream.</param>
    /// <param name="outputAudioCodec">The output audio codec.</param>
    /// <param name="mediaEncoder">The FFmpeg build, for the encoder's channel limit.</param>
    /// <returns>The channel count, or <c>null</c> without an audio stream.</returns>
    public static int? GetChannels(EncodingJobInfo state, MediaStream audioStream, string outputAudioCodec, IMediaEncoder mediaEncoder)
    {
        if (audioStream is null)
        {
            return null;
        }

        var request = state.BaseRequest;

        var codec = outputAudioCodec ?? string.Empty;

        int? resultChannels = state.GetRequestedAudioChannels(codec);

        var inputChannels = audioStream.Channels;

        if (inputChannels > 0)
        {
            resultChannels = inputChannels < resultChannels ? inputChannels : resultChannels ?? inputChannels;
        }

        if (EncodingHelper.IsCopyCodec(codec))
        {
            return resultChannels;
        }

        var audioEncoder = SelectEncoder(state, mediaEncoder);
        if (!_transcodeChannelLimits.TryGetValue(audioEncoder, out var transcoderChannelLimit))
        {
            // Set default max transcoding channels to 8 to prevent encoding errors due to asking for too many channels.
            transcoderChannelLimit = 8;
        }

        // Set resultChannels to minimum between resultChannels, TranscodingMaxAudioChannels, transcoderChannelLimit
        resultChannels = transcoderChannelLimit < resultChannels ? transcoderChannelLimit : resultChannels ?? transcoderChannelLimit;

        if (request.TranscodingMaxAudioChannels < resultChannels)
        {
            resultChannels = request.TranscodingMaxAudioChannels;
        }

        // Avoid transcoding to audio channels other than 1ch, 2ch, 6ch (5.1 layout) and 8ch (7.1 layout).
        // https://developer.apple.com/documentation/http_live_streaming/hls_authoring_specification_for_apple_devices
        if (state.TranscodingType != TranscodingJobType.Progressive
            && ((resultChannels > 2 && resultChannels < 6) || resultChannels == 7))
        {
            // We can let FFMpeg supply an extra LFE channel for 5ch and 7ch to make them 5.1 and 7.1
            if (resultChannels == 5)
            {
                resultChannels = 6;
            }
            else if (resultChannels == 7)
            {
                resultChannels = 8;
            }
            else
            {
                // For other weird layout, just downmix to stereo for compatibility
                resultChannels = 2;
            }
        }

        return resultChannels;
    }

    /// <summary>
    /// Gets the output audio bitrate.
    /// </summary>
    /// <param name="audioBitRate">The requested bitrate, if any.</param>
    /// <param name="audioCodec">The output audio codec.</param>
    /// <param name="audioStream">The source audio stream.</param>
    /// <param name="outputAudioChannels">The output channel count.</param>
    /// <returns>The bitrate, or <c>null</c> without an audio stream.</returns>
    public static int? GetBitrate(int? audioBitRate, string audioCodec, MediaStream audioStream, int? outputAudioChannels)
    {
        if (audioStream is null)
        {
            return null;
        }

        var inputChannels = audioStream.Channels ?? 0;
        var outputChannels = outputAudioChannels ?? 0;
        var bitrate = audioBitRate ?? int.MaxValue;

        if (string.IsNullOrEmpty(audioCodec)
            || string.Equals(audioCodec, "aac", StringComparison.OrdinalIgnoreCase)
            || string.Equals(audioCodec, "mp3", StringComparison.OrdinalIgnoreCase)
            || string.Equals(audioCodec, "opus", StringComparison.OrdinalIgnoreCase)
            || string.Equals(audioCodec, "vorbis", StringComparison.OrdinalIgnoreCase)
            || string.Equals(audioCodec, "ac3", StringComparison.OrdinalIgnoreCase)
            || string.Equals(audioCodec, "eac3", StringComparison.OrdinalIgnoreCase))
        {
#pragma warning disable SA1008
            return (inputChannels, outputChannels) switch
            {
                ( >= 6, >= 6 or 0) => Math.Min(640000, bitrate),
                ( > 0, > 0) => Math.Min(outputChannels * 128000, bitrate),
                ( > 0, _) => Math.Min(inputChannels * 128000, bitrate),
                (_, _) => Math.Min(384000, bitrate)
            };
#pragma warning restore SA1008
        }

        if (string.Equals(audioCodec, "dts", StringComparison.OrdinalIgnoreCase)
            || string.Equals(audioCodec, "dca", StringComparison.OrdinalIgnoreCase))
        {
#pragma warning disable SA1008
            return (inputChannels, outputChannels) switch
            {
                ( >= 6, >= 6 or 0) => Math.Min(768000, bitrate),
                ( > 0, > 0) => Math.Min(outputChannels * 136000, bitrate),
                ( > 0, _) => Math.Min(inputChannels * 136000, bitrate),
                (_, _) => Math.Min(672000, bitrate)
            };
#pragma warning restore SA1008
        }

        // Empty bitrate area is not allow on iOS
        // Default audio bitrate to 128K per channel if we don't have codec specific defaults
        // https://ffmpeg.org/ffmpeg-codecs.html#toc-Codec-Options
        return 128000 * (outputAudioChannels ?? audioStream.Channels ?? 2);
    }

    /// <summary>
    /// Renders the rate control of an encoded audio stream: the encoder's VBR mode when the job
    /// and the options allow it, a constant bitrate otherwise, nothing for a lossless codec.
    /// </summary>
    /// <param name="state">The encoding job.</param>
    /// <param name="encodingOptions">The encoding options.</param>
    /// <param name="encoder">The audio encoder.</param>
    /// <param name="losslessCheckCodec">The codec compared against <see cref="LosslessCodecs"/>.</param>
    /// <returns>The arguments with a leading space, or an empty string.</returns>
    public static string GetRateControl(EncodingJobInfo state, EncodingOptions encodingOptions, string encoder, string losslessCheckCodec)
    {
        var bitrate = state.OutputAudioBitrate;
        if (!bitrate.HasValue || LosslessCodecs.Contains(losslessCheckCodec, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        var vbrParam = GetVbrMode(encoder, bitrate.Value, state.OutputAudioChannels ?? 2);
        if (encodingOptions.EnableAudioVbr && state.EnableAudioVbrEncoding && vbrParam is not null)
        {
            return vbrParam;
        }

        return " -ab " + bitrate.Value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Renders the audio filter chain: stereo downmix and its boost, and the timestamp shift a
    /// burnt-in text subtitle needs.
    /// </summary>
    /// <param name="state">The encoding job.</param>
    /// <param name="encodingOptions">The encoding options.</param>
    /// <returns>The <c>-af</c> argument with a leading space, or an empty string.</returns>
    public static string GetFilters(EncodingJobInfo state, EncodingOptions encodingOptions)
    {
        var channels = state.OutputAudioChannels;

        var filters = new List<string>();

        if (channels is 2 && state.AudioStream?.Channels is > 2)
        {
            var hasDownMixFilter = DownMixAlgorithmsHelper.AlgorithmFilterStrings.TryGetValue((encodingOptions.DownMixStereoAlgorithm, DownMixAlgorithmsHelper.InferChannelLayout(state.AudioStream)), out var downMixFilterString);
            if (hasDownMixFilter)
            {
                filters.Add(downMixFilterString);
            }

            if (!encodingOptions.DownMixAudioBoost.Equals(1))
            {
                filters.Add("volume=" + encodingOptions.DownMixAudioBoost.ToString(CultureInfo.InvariantCulture));
            }
        }

        var isCopyingTimestamps = state.CopyTimestamps || state.TranscodingType != TranscodingJobType.Progressive;
        if (state.SubtitleStream is not null && state.SubtitleStream.IsTextSubtitleStream && EncodingHelper.ShouldEncodeSubtitle(state) && !isCopyingTimestamps)
        {
            var seconds = TimeSpan.FromTicks(state.StartTimeTicks ?? 0).TotalSeconds;

            filters.Add(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "asetpts=PTS-{0}/TB",
                    Math.Round(seconds)));
        }

        if (filters.Count > 0)
        {
            return " -af \"" + string.Join(',', filters) + "\"";
        }

        return string.Empty;
    }

    /// <summary>
    /// Renders the audio bitstream filters of an HLS job.
    /// </summary>
    /// <param name="state">The encoding job.</param>
    /// <param name="segmentContainer">The segment container.</param>
    /// <param name="mediaSourceContainer">The media source container.</param>
    /// <param name="mediaEncoder">The FFmpeg build, for its version.</param>
    /// <returns>The <c>-bsf:a</c> argument with a leading space, or an empty string.</returns>
    public static string GetBitStreamFilters(EncodingJobInfo state, string segmentContainer, string mediaSourceContainer, IMediaEncoder mediaEncoder)
    {
        var filters = new List<string>();

        var noiseFilter = GetCopiedAudioTrimFilter(state, mediaEncoder);
        if (!string.IsNullOrEmpty(noiseFilter))
        {
            filters.Add(noiseFilter);
        }

        var segmentFormat = EncodingHelper.GetSegmentFileExtension(segmentContainer).TrimStart('.');

        // Apply aac_adtstoasc bitstream filter when media source is in mpegts.
        if (string.Equals(segmentFormat, "mp4", StringComparison.OrdinalIgnoreCase)
            && (string.Equals(mediaSourceContainer, "ts", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mediaSourceContainer, "aac", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mediaSourceContainer, "hls", StringComparison.OrdinalIgnoreCase))
            && state.AudioStream.Codec?.Contains("aac", StringComparison.OrdinalIgnoreCase) == true)
        {
            filters.Add("aac_adtstoasc");
        }

        return filters.Count == 0
            ? string.Empty
            : " -bsf:a " + string.Join(',', filters);
    }

    internal static string GetVbrMode(string encoder, int bitrate, int channels)
    {
        var bitratePerChannel = bitrate / Math.Max(channels, 1);
        if (string.Equals(encoder, "libfdk_aac", StringComparison.OrdinalIgnoreCase))
        {
            return " -vbr:a " + bitratePerChannel switch
            {
                < 32000 => "1",
                < 48000 => "2",
                < 64000 => "3",
                < 96000 => "4",
                _ => "5"
            };
        }

        if (string.Equals(encoder, "libmp3lame", StringComparison.OrdinalIgnoreCase))
        {
            // lame's VBR is only good for a certain bitrate range
            // For very low and very high bitrate, use abr mode
            if (bitratePerChannel is < 122500 and > 48000)
            {
                return " -qscale:a " + bitratePerChannel switch
                {
                    < 64000 => "6",
                    < 88000 => "4",
                    < 112000 => "2",
                    _ => "0"
                };
            }

            return " -abr:a 1" + " -b:a " + bitrate;
        }

        if (string.Equals(encoder, "aac_at", StringComparison.OrdinalIgnoreCase))
        {
            // aac_at's CVBR mode
            return " -aac_at_mode:a 2" + " -b:a " + bitrate;
        }

        if (string.Equals(encoder, "libvorbis", StringComparison.OrdinalIgnoreCase))
        {
            return " -qscale:a " + bitratePerChannel switch
            {
                < 40000 => "0",
                < 56000 => "2",
                < 80000 => "4",
                < 112000 => "6",
                _ => "8"
            };
        }

        return null;
    }

    // When video is transcoded, accurate_seek (the default) trims video to the
    // exact seek point via decoder-side frame discard. But stream-copied audio
    // bypasses the decoder, so it starts from the nearest keyframe — potentially
    // seconds before the target. Use the noise bsf to drop copied audio packets
    // before the seek target, achieving the same trim precision without
    // re-encoding.
    // Important: make sure not to use it with wtv because it breaks seeking
    private static string GetCopiedAudioTrimFilter(EncodingJobInfo state, IMediaEncoder mediaEncoder)
    {
        if (state.TranscodingType is not TranscodingJobType.Hls
            || !state.IsVideoRequest
            || EncodingHelper.IsCopyCodec(state.OutputVideoCodec)
            || !EncodingHelper.IsCopyCodec(state.OutputAudioCodec)
            || string.Equals(state.InputContainer, "wtv", StringComparison.OrdinalIgnoreCase)
            || mediaEncoder.EncoderVersion < _minFFmpegNoiseBsfDrop)
        {
            return null;
        }

        var startTicks = state.BaseRequest.StartTimeTicks ?? 0;
        if (startTicks <= 0)
        {
            return null;
        }

        var seekSeconds = startTicks / (double)TimeSpan.TicksPerSecond;
        return string.Format(
            CultureInfo.InvariantCulture,
            "noise=drop='lt(pts*tb\\,{0:F3})'",
            seekSeconds);
    }
}
