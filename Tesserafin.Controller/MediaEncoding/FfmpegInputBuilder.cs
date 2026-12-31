#nullable disable

using System;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Extensions.Configuration;
using Tesserafin.Controller.Extensions;
using Tesserafin.Controller.Streaming;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;
using Tesserafin.Model.MediaInfo;
using IConfigurationManager = Tesserafin.Common.Configuration.IConfigurationManager;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Renders FFmpeg inputs in stream mapping order, keeping options scoped to their input.</summary>
internal sealed class FfmpegInputBuilder
{
    private readonly IMediaEncoder _mediaEncoder;
    private readonly IConfiguration _config;
    private readonly IConfigurationManager _configurationManager;

    internal FfmpegInputBuilder(IMediaEncoder mediaEncoder, IConfiguration config, IConfigurationManager configurationManager)
    {
        _mediaEncoder = mediaEncoder;
        _config = config;
        _configurationManager = configurationManager;
    }

    internal FfmpegArguments Build(EncodingJobInfo state, EncodingOptions options, FfmpegArguments hardware, bool softwareDecoder)
    {
        var arg = new StringBuilder();
        var playback = state.EncoderUsage == VideoEncoderUsage.Transcode;
        var subtitles = EncodingHelper.NeedsExternalSubtitleMuxing(state);
        var audio = state.AudioStream is { IsExternal: true };
        var pipe = state is StreamState { DirectStreamProvider: not null };
        var probe = playback || subtitles ? _config.GetFFmpegProbeOptions(state.MediaSource.AnalyzeDurationMs) : string.Empty;
        var seek = playback || subtitles || audio ? GetSeek(state) : string.Empty;
        if (playback)
        {
            AppendPlaybackOptions(arg, state, options, pipe, probe, seek);
        }

        if (!string.IsNullOrEmpty(hardware.ArgumentLine))
        {
            arg.Append(' ').Append(hardware.ArgumentLine);
        }

        var canvasArgs = GetGraphicalSubCanvasSize(state);
        arg.Append(canvasArgs);

        if (state.MediaSource.VideoType == VideoType.Dvd || state.MediaSource.VideoType == VideoType.BluRay)
        {
            var concatFilePath = Path.Join(_configurationManager.CommonApplicationPaths.CachePath, "concat", state.MediaSource.Id + ".concat");
            if (!File.Exists(concatFilePath))
            {
                _mediaEncoder.GenerateConcatConfig(state.MediaSource, concatFilePath);
            }

            arg.Append(" -f concat -safe 0 -i \"")
                .Append(concatFilePath)
                .Append("\" ");
        }
        else if (pipe)
        {
            // A live stream the server already holds open. Its MediaSource.Path is the
            // [Authorize]d /LiveTv/LiveStreamFiles/{id}/stream.ts URL, which ffmpeg - having no
            // session, no api key and no user - can only fetch anonymously and be refused. Read
            // the bytes off stdin instead; TranscodeManager pumps the provider into this
            // process's standard input. See DirectStreamPump for why that is transport and not
            // a new form of authorization.
            arg.Append(" -i pipe:0");
        }
        else
        {
            // A DVD image names its demuxer: FFmpeg does not detect dvdvideo from a path.
            var inputFormat = _mediaEncoder.GetInputFormatArgument(state.MediaSource);
            if (!string.IsNullOrEmpty(inputFormat))
            {
                arg.Append(' ').Append(inputFormat);
            }

            arg.Append(" -i ")
                .Append(_mediaEncoder.GetInputPathArgument(state));
        }

        if (subtitles)
        {
            var subtitlePath = state.SubtitleStream.Path;
            if (Path.GetExtension(subtitlePath.AsSpan()).Equals(".sub", StringComparison.OrdinalIgnoreCase))
            {
                var idxFile = Path.ChangeExtension(subtitlePath, ".idx");
                if (File.Exists(idxFile))
                {
                    subtitlePath = idxFile;
                }
            }

            arg.Append(probe).Append(seek).Append(canvasArgs);
            arg.Append(" -i file:\"").Append(subtitlePath).Append('"');
        }

        if (audio)
        {
            arg.Append(seek).Append(" -i \"").Append(state.AudioStream.Path).Append('"');
        }

        if (!softwareDecoder)
        {
            arg.Append(" -noautoscale");
        }

        return new FfmpegArguments(arg.ToString().Trim(), hardware.EnvironmentVariables);
    }

    private string GetSeek(EncodingJobInfo state)
    {
        var ticks = state.BaseRequest.StartTimeTicks ?? 0;
        if (ticks <= 0)
        {
            return string.Empty;
        }

        // At an exact keyframe FFmpeg can seek to the previous one during HLS remuxing.
        if (state.IsVideoRequest && state.TranscodingType == TranscodingJobType.Hls && EncodingHelper.IsCopyCodec(state.OutputVideoCodec))
        {
            const long offset = TimeSpan.TicksPerSecond / 2;
            ticks = Math.Min(ticks, long.MaxValue - offset) + offset;
        }

        // Leave the muxer at least five seconds of packets when the duration is known.
        if (state.RunTimeTicks is > 0)
        {
            ticks = Math.Min(ticks, Math.Max(0, state.RunTimeTicks.Value - (5 * TimeSpan.TicksPerSecond)));
        }

        return " -ss " + _mediaEncoder.GetTimeParameter(ticks);
    }

    private void AppendPlaybackOptions(StringBuilder arg, EncodingJobInfo state, EncodingOptions options, bool pipe, string probe, string seek)
    {
        arg.Append(probe);
        if (!pipe && state.RemoteHttpHeaders.TryGetValue("User-Agent", out var userAgent))
        {
            arg.Append(" -user_agent \"").Append(userAgent).Append('"');
        }

        if (!pipe && state.RemoteHttpHeaders.TryGetValue("Referer", out var referer))
        {
            arg.Append(" -referer \"").Append(referer).Append('"');
        }

        arg.Append(seek);
        if (!pipe && state.InputProtocol == MediaProtocol.Rtsp)
        {
            arg.Append(" -rtsp_transport tcp+udp -rtsp_flags prefer_tcp");
        }

        if (!string.IsNullOrEmpty(state.InputAudioSync))
        {
            arg.Append(" -async ").Append(state.InputAudioSync);
        }

        // The -fps_mode option cannot be applied to input
        if (!string.IsNullOrEmpty(state.InputVideoSync) && _mediaEncoder.EncoderVersion < new Version(5, 1))
        {
            arg.Append(EncodingHelper.GetVideoSyncOption(state.InputVideoSync, _mediaEncoder.EncoderVersion));
        }

        int readrate = 0;
        if (state.ReadInputAtNativeFramerate && state.InputProtocol != MediaProtocol.Rtsp)
        {
            readrate = 1;
            arg.Append(" -re");
        }
        else if (state.VideoStream is not null
            && state.TranscodingType == TranscodingJobType.Hls
            && EncodingHelper.IsCopyCodec(state.OutputVideoCodec)
            && _mediaEncoder.EncoderVersion >= new Version(5, 0))
        {
            // A copy is read from a fast drive in seconds, and would then have written the whole
            // film before the first of its segments could be deleted.
            readrate = 10;
            arg.Append(CultureInfo.InvariantCulture, $" -readrate {readrate}");
            if (_mediaEncoder.EncoderVersion >= new Version(6, 1))
            {
                // The viewer waits for the first segments: the limit starts after the first minute.
                arg.Append(" -readrate_initial_burst 60");
            }
        }

        // Set a larger catchup value to revert to the old behavior,
        // otherwise, remuxing might stall due to this new option
        if (readrate > 0 && _mediaEncoder.EncoderVersion >= new Version(8, 0))
        {
            arg.Append(CultureInfo.InvariantCulture, $" -readrate_catchup {readrate * 100}");
        }

        var flags = (state.IgnoreInputDts ? "+igndts" : string.Empty)
            + (state.IgnoreInputIndex ? "+ignidx" : string.Empty)
            + (state.GenPtsInput || EncodingHelper.IsCopyCodec(state.OutputVideoCodec) ? "+genpts" : string.Empty)
            + (state.DiscardCorruptFramesInput ? "+discardcorrupt" : string.Empty)
            + (state.EnableFastSeekInput ? "+fastseek" : string.Empty);
        if (flags.Length > 0)
        {
            arg.Append(" -fflags ").Append(flags);
        }

        if (state.IsVideoRequest && state.VideoType == VideoType.VideoFile && options.HardwareAccelerationType != HardwareAccelerationType.none)
        {
            var inputFormat = EncodingHelper.GetInputFormat(state.InputContainer);
            if (!string.IsNullOrEmpty(inputFormat))
            {
                arg.Append(" -f ").Append(inputFormat);
            }
        }

        if (state.MediaSource.RequiresLooping && !pipe)
        {
            arg.Append(" -stream_loop -1 -reconnect_at_eof 1 -reconnect_streamed 1 -reconnect_delay_max 2");
        }
    }

    private static string GetGraphicalSubCanvasSize(EncodingJobInfo state)
    {
        // DVBSUB uses the fixed canvas size 720x576
        if (state.SubtitleStream is not null
            && EncodingHelper.ShouldEncodeSubtitle(state)
            && !state.SubtitleStream.IsTextSubtitleStream
            && !string.Equals(state.SubtitleStream.Codec, "DVBSUB", StringComparison.OrdinalIgnoreCase))
        {
            var subtitleWidth = state.SubtitleStream?.Width;
            var subtitleHeight = state.SubtitleStream?.Height;

            if (subtitleWidth.HasValue
                && subtitleHeight.HasValue
                && subtitleWidth.Value > 0
                && subtitleHeight.Value > 0)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    " -canvas_size {0}x{1}",
                    subtitleWidth.Value,
                    subtitleHeight.Value);
            }
        }

        return string.Empty;
    }
}
