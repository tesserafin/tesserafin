using System;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Renders FFmpeg options without querying a device or reading mutable job state.</summary>
internal static class VideoRateControlRenderer
{
    internal static string Render(VideoRateControlPlan plan) => PresetArguments(plan) + BitrateArguments(plan);

    private static string PresetArguments(VideoRateControlPlan plan)
    {
        var preset = plan.Preset;
        var slow = preset is EncoderPreset.veryslow or EncoderPreset.slower or EncoderPreset.slow;
        switch (plan.Encoder)
        {
            case "LIBX264":
            case "LIBX265":
                var fallback = plan.Encoder == "LIBX265" ? 28 : 23;
                var crf = plan.Crf is >= 0 and <= 51 ? plan.Crf : fallback;
                return FormattableString.Invariant($" -preset {(preset == EncoderPreset.auto ? EncoderPreset.veryfast : preset)} -crf {crf}");
            case "LIBSVTAV1":
                return preset switch
                {
                    EncoderPreset.veryslow => " -preset 5",
                    EncoderPreset.slower => " -preset 6",
                    EncoderPreset.slow => " -preset 7",
                    EncoderPreset.medium => " -preset 8",
                    EncoderPreset.fast => " -preset 9",
                    EncoderPreset.veryfast => " -preset 11",
                    EncoderPreset.superfast => " -preset 12",
                    EncoderPreset.ultrafast => " -preset 13",
                    _ => " -preset 10"
                };
            case "H264_VAAPI" or "HEVC_VAAPI" or "AV1_VAAPI" when plan.IntelIhd:
                return preset switch
                {
                    EncoderPreset.veryslow => " -compression_level 1",
                    EncoderPreset.slower => " -compression_level 2",
                    EncoderPreset.slow => " -compression_level 3",
                    EncoderPreset.medium => " -compression_level 4",
                    EncoderPreset.fast => " -compression_level 5",
                    EncoderPreset.faster => " -compression_level 6",
                    EncoderPreset.veryfast or EncoderPreset.superfast or EncoderPreset.ultrafast => " -compression_level 7",
                    _ => string.Empty
                };
            case "H264_QSV" or "HEVC_QSV" or "AV1_QSV":
                return " -preset " + (slow || preset is EncoderPreset.medium or EncoderPreset.fast or EncoderPreset.faster ? preset : EncoderPreset.veryfast);
            case "H264_NVENC" or "HEVC_NVENC" or "AV1_NVENC":
                return preset switch
                {
                    EncoderPreset.veryslow => " -preset p7",
                    EncoderPreset.slower => " -preset p6",
                    EncoderPreset.slow => " -preset p5",
                    EncoderPreset.medium => " -preset p4",
                    EncoderPreset.fast => " -preset p3",
                    EncoderPreset.faster => " -preset p2",
                    _ => " -preset p1"
                };
            case "H264_AMF" or "HEVC_AMF" or "AV1_AMF":
                var quality = slow ? " -quality quality" : preset == EncoderPreset.medium ? " -quality balanced" : " -quality speed";
                var header = plan.Encoder switch
                {
                    "HEVC_AMF" => " -header_insertion_mode gop -gops_per_idr 1",
                    "AV1_AMF" => " -header_insertion_mode gop",
                    _ => string.Empty
                };
                return quality + header;
            case "H264_VIDEOTOOLBOX" or "HEVC_VIDEOTOOLBOX":
                return slow || preset == EncoderPreset.medium ? " -prio_speed 0" : " -prio_speed 1";
            default:
                return string.Empty;
        }
    }

    private static string BitrateArguments(VideoRateControlPlan plan)
    {
        if (plan.Bitrate is not int bitrate)
        {
            return string.Empty;
        }

        int buffer = Clamp(2L * bitrate);
        switch (plan.Encoder)
        {
            case "LIBSVTAV1":
                return FormattableString.Invariant($" -b:v {bitrate} -bufsize {buffer}");
            case "LIBX264" or "LIBX265":
                return FormattableString.Invariant($" -maxrate {bitrate} -bufsize {buffer}");
            case "H264_QSV" or "HEVC_QSV" or "AV1_QSV":
                // Trigger VBR with maxrate one above target. Lower H.264 levels need a strict CPB.
                bitrate = plan.Encoder == "H264_QSV" ? Math.Max(1000, bitrate) : bitrate;
                var macroblocks = plan.Encoder == "AV1_QSV" ? string.Empty : " -mbbrc 1";
                long occupancy = plan.StrictQsvBuffer ? bitrate : 2L * bitrate;
                return FormattableString.Invariant($"{macroblocks} -b:v {bitrate} -maxrate {Clamp(bitrate + 1L)} -rc_init_occupancy {Clamp(occupancy)} -bufsize {Clamp(2 * occupancy)}");
            case "H264_AMF" or "HEVC_AMF":
                return FormattableString.Invariant($" -rc cbr -qmin 0 -qmax 32 -b:v {bitrate} -maxrate {bitrate} -bufsize {buffer}");
            case "H264_VAAPI" or "HEVC_VAAPI" or "AV1_VAAPI":
                // VAAPI rejects a zero target (#55). The i965 driver can pixelate in VBR mode.
                return bitrate <= 0 ? string.Empty : FormattableString.Invariant($" -rc_mode {(plan.IntelI965 ? "CBR" : "VBR")} -b:v {bitrate} -maxrate {bitrate} -bufsize {buffer}");
            case "H264_VIDEOTOOLBOX" or "HEVC_VIDEOTOOLBOX":
                // Large maxrate and bufsize values can hang VideoToolbox.
                return FormattableString.Invariant($" -b:v {bitrate} -qmin -1 -qmax -1");
            default:
                // MJPEG uses native quality control when no target is available (#61).
                return bitrate <= 0 && plan.Encoder.StartsWith("MJPEG", StringComparison.Ordinal)
                    ? string.Empty
                    : FormattableString.Invariant($" -b:v {bitrate} -maxrate {bitrate} -bufsize {buffer}");
        }
    }

    private static int Clamp(long value) => (int)Math.Min(value, int.MaxValue);
}
