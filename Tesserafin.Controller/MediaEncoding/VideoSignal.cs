using System;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Source properties used to select a tone mapper for the retained decoder.</summary>
internal readonly record struct VideoSignal(VideoRange Range, VideoRangeType Type, int Depth, bool Hevc)
{
    internal bool IsHdr => Range == VideoRange.HDR && Depth >= 10;

    internal bool RequiresDoviReshaping => Type == VideoRangeType.DOVI;

    internal bool IsDolbyVision => HasHdr10BaseLayer(Type)
        || Type is VideoRangeType.DOVI or VideoRangeType.DOVIWithHLG or VideoRangeType.DOVIWithSDR;

    internal bool SupportsIntelVpp => IsHdr && (Type is VideoRangeType.HDR10 or VideoRangeType.HDR10Plus || HasHdr10BaseLayer(Type));

    // Native VideoToolbox mishandles profile 5. HLG is supported independently of HDR10.
    internal bool SupportsNativeVideoToolbox => SupportsIntelVpp || (IsHdr && Type == VideoRangeType.HLG);

    internal bool SupportsVulkan => IsHdr && Depth == 10;

    internal static VideoSignal From(MediaStream? stream)
    {
        if (stream is null)
        {
            return default;
        }

        var (range, type) = stream.GetVideoColorRange();
        return new VideoSignal(range, type, BitDepth(stream), string.Equals(stream.Codec, "hevc", StringComparison.OrdinalIgnoreCase));
    }

    internal static bool IsHevcRangeExtension(MediaStream? stream)
        => stream is not null && HardwareDecoderSelector.CanonicalCodec(stream.Codec) == "hevc"
            && (string.Equals(stream.Profile, "Rext", StringComparison.OrdinalIgnoreCase)
                || stream.PixelFormat?.ToUpperInvariant() is "YUV420P12LE" or "YUV422P" or "YUV422P10LE"
                    or "YUV422P12LE" or "YUV444P" or "YUV444P10LE" or "YUV444P12LE");

    // Pixel layout takes precedence when a container reports a lower bit depth.
    internal static int BitDepth(MediaStream stream) => stream.PixelFormat?.ToUpperInvariant() switch
    {
        "YUV420P10LE" or "YUV422P10LE" or "YUV444P10LE" => 10,
        "YUV420P12LE" or "YUV422P12LE" or "YUV444P12LE" => 12,
        _ => stream.BitDepth ?? 8
    };

    internal bool SupportsGpu(DecoderBackend decoder, Version? version)
    {
        if (!IsHdr || !RequiresDoviReshaping)
        {
            return IsHdr;
        }

        // Without an HDR10 base layer the decoder must expose the Dolby Vision RPU.
        return decoder switch
        {
            DecoderBackend.Rkmpp => Hevc && version >= new Version(7, 1, 1),
            DecoderBackend.Software or DecoderBackend.Cuda or DecoderBackend.Vaapi
                or DecoderBackend.D3d11 or DecoderBackend.VideoToolbox => true,
            _ => false
        };
    }

    private static bool HasHdr10BaseLayer(VideoRangeType type) => type is VideoRangeType.DOVIWithHDR10
        or VideoRangeType.DOVIWithEL or VideoRangeType.DOVIWithHDR10Plus
        or VideoRangeType.DOVIWithELHDR10Plus or VideoRangeType.DOVIInvalid;
}
