using System;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Codec and surface restrictions shared by hardware input routes.</summary>
internal static class HardwareDecoderSelector
{
    internal static string? CanonicalCodec(string? codec) => codec?.ToUpperInvariant() switch
    {
        "AVC" or "H264" => "h264",
        "H265" or "HEVC" => "hevc",
        "VP8" => "vp8",
        "VP9" => "vp9",
        "AV1" => "av1",
        "MPEG1VIDEO" => "mpeg1video",
        "MPEG2VIDEO" => "mpeg2video",
        "MPEG4" => "mpeg4",
        "VC1" => "vc1",
        _ => null
    };

    internal static bool SupportsFormat(
        HardwareAccelerationType device,
        string codec,
        string? pixelFormat,
        int depth,
        string? profile,
        bool appleSilicon,
        bool appleHi10P)
    {
        var format = pixelFormat?.ToUpperInvariant();
        var eight = format is "YUV420P" or "YUVJ420P";
        var standard = eight || format == "YUV420P10LE";
        var vt = device == HardwareAccelerationType.videotoolbox;
        var rockchip = device == HardwareAccelerationType.rkmpp;
        if (codec == "h264")
        {
            // Some 4:2:2 / 4:4:4 profiles are reported with a 4:2:0 pixel format.
            if (!(vt && appleSilicon) && (profile?.Contains("4:2:2", StringComparison.Ordinal) == true
                || profile?.Contains("4:4:4", StringComparison.Ordinal) == true))
            {
                return false;
            }

            var hi10 = rockchip || (vt && appleSilicon && appleHi10P);
            return hi10 ? standard : eight && depth != 10;
        }

        return codec switch
        {
            "mpeg1video" => eight && rockchip,
            "mpeg2video" => eight && !vt,
            "mpeg4" => eight && (rockchip || device == HardwareAccelerationType.nvenc),
            "vc1" => eight && !vt && !rockchip,
            "vp8" => eight && device != HardwareAccelerationType.amf,
            "vp9" => standard,
            "av1" => standard || (vt && format == "YUV420P12LE"),
            "hevc" when device is HardwareAccelerationType.amf or HardwareAccelerationType.rkmpp => standard,
            "hevc" when format is "YUV422P" or "YUV422P10LE" or "YUV422P12LE" => device != HardwareAccelerationType.nvenc,
            "hevc" => standard || format is "YUV444P" or "YUV444P10LE" or "YUV444P12LE" or "YUV420P12LE",
            _ => false
        };
    }

    internal static string? NamedDecoder(DecoderBackend backend, string codec, bool enhancedNvdec)
    {
        var prefix = codec == "mpeg2video" ? "mpeg2" : codec;
        return backend switch
        {
            DecoderBackend.Qsv => prefix + "_qsv",
            DecoderBackend.Cuda when !enhancedNvdec => prefix + "_cuvid",
            _ => null
        };
    }

    internal static HardwareDecoderPlan Select(
        DecoderBackend backend,
        string codec,
        int depth,
        bool hardwareSurface,
        bool rotated,
        bool baseline,
        bool enhancedNvdec,
        bool modernFfmpeg,
        bool allowAfbc,
        string? namedDecoder)
    {
        // RKMPP 10-bit frames require a hardware surface.
        if (backend == DecoderBackend.Software || (backend == DecoderBackend.Rkmpp && depth == 10 && !hardwareSurface))
        {
            return default;
        }

        var native = backend is DecoderBackend.Vaapi or DecoderBackend.D3d11;
        var enhanced = backend == DecoderBackend.Cuda && enhancedNvdec;
        // FFmpeg before 6.0 needs the native AV1 decoder explicitly.
        if (!modernFfmpeg && codec == "av1" && (native || enhanced))
        {
            namedDecoder = "av1";
        }

        return new HardwareDecoderPlan(
            backend,
            hardwareSurface,
            rotated && modernFfmpeg,
            native && codec == "h264" && baseline,
            enhanced,
            enhanced && modernFfmpeg,
            // AV1 AFBC is broken on RK3588.
            backend == DecoderBackend.Rkmpp && hardwareSurface && allowAfbc && codec is "h264" or "hevc" or "vp9",
            namedDecoder);
    }
}
