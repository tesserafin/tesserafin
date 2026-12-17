using System;
using System.Globalization;
using System.Text;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Formats the quality part of the FFmpeg command from captured values only.</summary>
internal static class VideoQualityRenderer
{
    internal static string Render(VideoQualityPlan plan)
    {
        var args = new StringBuilder();
        if (plan.LowPower)
        {
            args.Append(" -low_power 1");
        }

        if (plan.LimitAsyncDepth)
        {
            args.Append(" -async_depth 1");
        }

        args.Append(VideoRateControlRenderer.Render(plan.RateControl));
        if (plan.FrameRate is double rate)
        {
            args.Append(" -r ").Append(rate.ToString(CultureInfo.InvariantCulture));
        }

        var encoder = plan.RateControl.Encoder;
        var profile = Profile(encoder, plan.Profile);
        if (!string.IsNullOrEmpty(profile))
        {
            args.Append(" -profile:v:0 ").Append(profile);
        }

        var level = Level(plan.RateControl, plan.Level);
        if (!string.IsNullOrEmpty(level))
        {
            args.Append(" -level ").Append(level);
        }

        switch (encoder)
        {
            case "LIBX264":
                args.Append(" -x264opts:0 subme=0:me_range=16:rc_lookahead=10:me=hex:open_gop=0");
                break;
            case "LIBX265":
                args.Append(" -x265-params:0 no-scenecut=1:no-open-gop=1:no-info=1");
                if (plan.RateControl.Preset < EncoderPreset.ultrafast)
                {
                    args.Append(":subme=3:merange=25:rc-lookahead=10:me=star:ctu=32:max-tu-size=32:min-cu-size=16:rskip=2:rskip-edge-threshold=2:no-sao=1:no-strong-intra-smoothing=1");
                }

                break;
            case "LIBSVTAV1" when plan.SvtAv1Parameters:
                args.Append(" -svtav1-params:0 rc=1:tune=0:film-grain=0:enable-overlays=1:enable-tf=0");
                break;
            case "H264_VAAPI" or "HEVC_VAAPI" when plan.DisableA53Captions:
                // Avoid oversized access units with A53 closed captions.
                args.Append(" -sei -a53_cc");
                break;
        }

        return args.ToString();
    }

    private static string Profile(string encoder, string profile)
    {
        if (encoder is "AV1_NVENC" or "H264_V4L2M2M")
        {
            return string.Empty;
        }

        return profile switch
        {
            "extended" => "main",
            "high" or "professional" when encoder.Contains("AV1", StringComparison.Ordinal) => "main",
            "baseline" or "constrainedbaseline" when encoder is "H264_VAAPI" or "H264_AMF" => "constrained_baseline",
            "constrainedbaseline" when encoder == "H264_VIDEOTOOLBOX" => "constrained_baseline",
            "constrainedbaseline" when encoder is "LIBX264" or "H264_QSV" or "H264_NVENC" or "H264_RKMPP" => "baseline",
            "constrainedhigh" when encoder is "H264_AMF" or "H264_VIDEOTOOLBOX" => "constrained_high",
            "constrainedhigh" or "progressivehigh" when encoder is "LIBX264" or "H264_QSV" or "H264_NVENC" or "H264_VAAPI" or "H264_RKMPP" => "high",
            "high10" => "high",
            _ => profile
        };
    }

    private static string? Level(VideoRateControlPlan rate, string? level)
    {
        if (level is null)
        {
            return null;
        }

        switch (rate.Encoder)
        {
            // NVENC and x265 can fail instead of adjusting an unsupported level.
            case "H264_NVENC" or "HEVC_NVENC" or "AV1_NVENC" or "LIBX265":
                return null;
            // Explicit levels can corrupt frames on non-Intel VAAPI drivers.
            case "H264_VAAPI" or "HEVC_VAAPI" or "AV1_VAAPI" when !rate.IntelIhd && !rate.IntelI965:
                return null;
            case "HEVC_QSV":
                return double.TryParse(level, CultureInfo.InvariantCulture, out var hevc)
                    ? (hevc / 3).ToString(CultureInfo.InvariantCulture)
                    : null;
            case "AV1_QSV" or "LIBSVTAV1":
                // AV1 level indices encode four minor levels per major, starting at 2.0.
                return int.TryParse(level, NumberStyles.Any, CultureInfo.InvariantCulture, out var index)
                    ? (((2 + (index >> 2)) * 10) + (index & 3)).ToString(CultureInfo.InvariantCulture)
                    : null;
            default:
                return level;
        }
    }
}
