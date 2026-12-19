#nullable disable

using System;
using System.Globalization;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// Chooses the output video bitrate and framerate of a job, and renders its HLS keyframe placement.
/// </summary>
public static class VideoRateArguments
{
    /// <summary>
    /// Gets the output video bitrate: the request's ceiling, never above the source unless upscaling,
    /// scaled for the codec change.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="videoStream">The source video stream.</param>
    /// <param name="outputVideoCodec">The output video codec.</param>
    /// <returns>The bitrate, 0 when nothing names one.</returns>
    public static int GetBitrate(BaseEncodingJobOptions request, MediaStream videoStream, string outputVideoCodec)
    {
        // A client that names no limit asks for no reduction: aim at the source's quality. Left at
        // zero, the output read as "the lowest bitrate there is" (416 pixels wide, whatever the source).
        var bitrate = request.VideoBitRate ?? videoStream?.BitRate;

        if (videoStream is not null)
        {
            var isUpscaling = request.Height.HasValue
                && videoStream.Height.HasValue
                && request.Height.Value > videoStream.Height.Value
                && request.Width.HasValue
                && videoStream.Width.HasValue
                && request.Width.Value > videoStream.Width.Value;

            // Don't allow bitrate increases unless upscaling
            if (!isUpscaling && request.VideoBitRate.HasValue && bitrate.HasValue && videoStream.BitRate.HasValue)
            {
                bitrate = GetMinBitrate(videoStream.BitRate.Value, bitrate.Value);
            }

            if (bitrate.HasValue)
            {
                var inputVideoCodec = videoStream.Codec;
                bitrate = ScaleBitrate(bitrate.Value, inputVideoCodec, outputVideoCodec);

                // If a max bitrate was requested, don't let the scaled bitrate exceed it
                if (request.VideoBitRate.HasValue)
                {
                    bitrate = Math.Min(bitrate.Value, request.VideoBitRate.Value);
                }
            }
        }

        // Cap the max target bitrate to 400 Mbps.
        // No consumer or professional hardware transcode target exceeds this value
        // (Intel QSV tops out at ~300 Mbps for H.264; HEVC High Tier Level 5.x is ~240 Mbps).
        // Without this cap, plugin-provided MPEG-TS streams with no usable bitrate metadata
        // can produce unreasonably large -bufsize/-maxrate values for the encoder.
        // Note: the existing FallbackMaxStreamingBitrate mechanism (default 30 Mbps) only
        // applies when a LiveStreamId is set (M3U/HDHR sources). Plugin streams and other
        // sources that bypass the LiveTV pipeline are not covered by it.
        const int MaxSaneBitrate = 400_000_000; // 400 Mbps
        return Math.Min(bitrate ?? 0, MaxSaneBitrate);
    }

    /// <summary>
    /// Scales a bitrate for a change of codec efficiency, and lifts low bitrates.
    /// </summary>
    /// <param name="bitrate">The bitrate.</param>
    /// <param name="inputVideoCodec">The source codec.</param>
    /// <param name="outputVideoCodec">The output codec.</param>
    /// <returns>The scaled bitrate.</returns>
    public static int ScaleBitrate(int bitrate, string inputVideoCodec, string outputVideoCodec)
    {
        var inputScaleFactor = GetVideoBitrateScaleFactor(inputVideoCodec);
        var outputScaleFactor = GetVideoBitrateScaleFactor(outputVideoCodec);

        // Don't scale the real bitrate lower than the requested bitrate
        var scaleFactor = Math.Max(outputScaleFactor / inputScaleFactor, 1);

        if (bitrate <= 500000)
        {
            scaleFactor = Math.Max(scaleFactor, 4);
        }
        else if (bitrate <= 1000000)
        {
            scaleFactor = Math.Max(scaleFactor, 3);
        }
        else if (bitrate <= 2000000)
        {
            scaleFactor = Math.Max(scaleFactor, 2.5);
        }
        else if (bitrate <= 3000000)
        {
            scaleFactor = Math.Max(scaleFactor, 2);
        }
        else if (bitrate >= 30000000)
        {
            // Don't scale beyond 30Mbps, it is hardly visually noticeable for most codecs with our prefer speed encoding
            // and will cause extremely high bitrate to be used for av1->h264 transcoding that will overload clients and encoders
            scaleFactor = 1;
        }

        return Convert.ToInt32(scaleFactor * bitrate);
    }

    /// <summary>
    /// Gets the output framerate: the requested one, or the requested ceiling when the source exceeds it.
    /// </summary>
    /// <param name="state">The encoding job.</param>
    /// <returns>The framerate, or <c>null</c> to keep the source's.</returns>
    public static double? GetFramerate(EncodingJobInfo state)
    {
        var request = state.BaseRequest;

        if (request.Framerate.HasValue)
        {
            return request.Framerate.Value;
        }

        var maxrate = request.MaxFramerate;

        if (maxrate.HasValue && state.VideoStream is not null)
        {
            var contentRate = state.VideoStream.ReferenceFrameRate;

            if (contentRate.HasValue && contentRate.Value > maxrate.Value)
            {
                return maxrate;
            }
        }

        return null;
    }

    /// <summary>
    /// Renders the arguments that place a keyframe at the start of every HLS segment.
    /// </summary>
    /// <param name="state">The encoding job.</param>
    /// <param name="codec">The video encoder.</param>
    /// <param name="segmentLength">The segment length, in seconds.</param>
    /// <param name="mediaEncoder">The FFmpeg build, for the VA-API device vendor.</param>
    /// <returns>The arguments, each with a leading space.</returns>
    public static string GetHlsKeyFrameArguments(EncodingJobInfo state, string codec, int segmentLength, IMediaEncoder mediaEncoder)
    {
        var args = string.Empty;
        var gopArg = string.Empty;

        var keyFrameArg = string.Format(
            CultureInfo.InvariantCulture,
            " -force_key_frames:0 \"expr:gte(t,n_forced*{0})\"",
            segmentLength);

        var framerate = state.VideoStream?.RealFrameRate;
        if (framerate.HasValue)
        {
            // This is to make sure keyframe interval is limited to our segment,
            // as forcing keyframes is not enough.
            // Example: we encoded half of desired length, then codec detected
            // scene cut and inserted a keyframe; next forced keyframe would
            // be created outside of segment, which breaks seeking.
            gopArg = string.Format(
                CultureInfo.InvariantCulture,
                " -g:v:0 {0} -keyint_min:v:0 {0}",
                Math.Ceiling(segmentLength * framerate.Value));
        }

        // Unable to force key frames using these encoders, set key frames by GOP.
        if (string.Equals(codec, "h264_qsv", StringComparison.OrdinalIgnoreCase)
            || string.Equals(codec, "h264_nvenc", StringComparison.OrdinalIgnoreCase)
            || string.Equals(codec, "h264_amf", StringComparison.OrdinalIgnoreCase)
            || string.Equals(codec, "h264_rkmpp", StringComparison.OrdinalIgnoreCase)
            || string.Equals(codec, "hevc_qsv", StringComparison.OrdinalIgnoreCase)
            || string.Equals(codec, "hevc_nvenc", StringComparison.OrdinalIgnoreCase)
            || string.Equals(codec, "hevc_rkmpp", StringComparison.OrdinalIgnoreCase)
            || string.Equals(codec, "av1_qsv", StringComparison.OrdinalIgnoreCase)
            || string.Equals(codec, "av1_nvenc", StringComparison.OrdinalIgnoreCase)
            || string.Equals(codec, "av1_amf", StringComparison.OrdinalIgnoreCase)
            || string.Equals(codec, "libsvtav1", StringComparison.OrdinalIgnoreCase))
        {
            args += gopArg;
        }
        else if (string.Equals(codec, "libx264", StringComparison.OrdinalIgnoreCase)
                 || string.Equals(codec, "libx265", StringComparison.OrdinalIgnoreCase)
                 || string.Equals(codec, "h264_vaapi", StringComparison.OrdinalIgnoreCase)
                 || string.Equals(codec, "hevc_vaapi", StringComparison.OrdinalIgnoreCase)
                 || string.Equals(codec, "av1_vaapi", StringComparison.OrdinalIgnoreCase))
        {
            args += keyFrameArg;

            // prevent the libx264 from post processing to break the set keyframe.
            if (string.Equals(codec, "libx264", StringComparison.OrdinalIgnoreCase))
            {
                args += " -sc_threshold:v:0 0";
            }
        }
        else
        {
            args += keyFrameArg + gopArg;
        }

        // The in-band Parameter Sets generated by the AMD HEVC VA-API encoder is inconsistent
        // with the extradata generated by ffmpeg, causing decoding failures when using hvc1.
        if (string.Equals(codec, "hevc_vaapi", StringComparison.OrdinalIgnoreCase)
            && mediaEncoder.IsVaapiDeviceAmd)
        {
            // Extracting the extradata from the in-band PS to bypass the issue.
            // This can be removed once the issue is resolved in libva or Mesa.
            // Transcoding is unavoidable here, so using BSF will not conflict with BSF in remuxing.
            args += " -flags:v -global_header -bsf:v extract_extradata=remove=0";
        }

        return args;
    }

    private static int GetMinBitrate(int sourceBitrate, int requestedBitrate)
    {
        // these values were chosen from testing to improve low bitrate streams
        if (sourceBitrate <= 2000000)
        {
            sourceBitrate = Convert.ToInt32(sourceBitrate * 2.5);
        }
        else if (sourceBitrate <= 3000000)
        {
            sourceBitrate *= 2;
        }

        var bitrate = Math.Min(sourceBitrate, requestedBitrate);

        return bitrate;
    }

    private static double GetVideoBitrateScaleFactor(string codec)
    {
        // hevc & vp9 - 40% more efficient than h.264
        if (string.Equals(codec, "h265", StringComparison.OrdinalIgnoreCase)
            || string.Equals(codec, "hevc", StringComparison.OrdinalIgnoreCase)
            || string.Equals(codec, "vp9", StringComparison.OrdinalIgnoreCase))
        {
            return .6;
        }

        // av1 - 50% more efficient than h.264
        if (string.Equals(codec, "av1", StringComparison.OrdinalIgnoreCase))
        {
            return .5;
        }

        return 1;
    }
}
