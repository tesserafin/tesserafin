using System;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>The output encoder and the device it actually uses after software fallback.</summary>
internal readonly record struct VideoEncoderSelection(string Name, HardwareAccelerationType Device)
{
    internal static VideoEncoderSelection Select(EncodingJobInfo state, EncodingOptions options, IMediaEncoder capabilities, bool allowHardwareEncoding)
    {
        var requested = state.OutputVideoCodec;
        if (string.IsNullOrEmpty(requested) || !EncodingHelper.ContainerValidationRegex().IsMatch(requested))
        {
            return new("copy", HardwareAccelerationType.none);
        }

        var device = options.HardwareAccelerationType;
        var (codec, software) = requested.ToUpperInvariant() switch
        {
            "H264" => ("h264", "libx264"),
            "HEVC" or "H265" => ("hevc", "libx265"),
            "AV1" => ("av1", "libsvtav1"),
            "MJPEG" => ("mjpeg", "mjpeg"),
            _ => (null, null)
        };
        if (codec is null)
        {
            // Explicit FFmpeg names are already resolved. Match only a complete device suffix.
#pragma warning disable CA1308 // FFmpeg codec names are lowercase.
            var name = requested.ToLowerInvariant();
#pragma warning restore CA1308
            return new(name, name.EndsWith("_" + device, StringComparison.Ordinal) ? device : HardwareAccelerationType.none);
        }

        // Folder rips can leave FFmpeg retrying MFX initialization indefinitely.
        if (state.VideoType == VideoType.VideoFile && allowHardwareEncoding && options.EnableHardwareEncoding
            && device is HardwareAccelerationType.amf or HardwareAccelerationType.nvenc or HardwareAccelerationType.qsv
                or HardwareAccelerationType.vaapi or HardwareAccelerationType.videotoolbox or HardwareAccelerationType.v4l2m2m or HardwareAccelerationType.rkmpp
            && (codec != "mjpeg" || SupportsMjpeg(device, state.EncoderUsage, capabilities)))
        {
            var candidate = codec + "_" + device;
            if (capabilities.SupportsEncoder(candidate))
            {
                return new(candidate, device);
            }
        }

        return new(software!, HardwareAccelerationType.none);
    }

    private static bool SupportsMjpeg(HardwareAccelerationType device, VideoEncoderUsage usage, IMediaEncoder capabilities)
        => device switch
        {
            // Only image extraction supplies an explicit validated quality for VAAPI MJPEG (#61).
            HardwareAccelerationType.vaapi => usage == VideoEncoderUsage.ImageExtraction && capabilities.IsVaapiDeviceInteliHD,
            HardwareAccelerationType.qsv or HardwareAccelerationType.videotoolbox or HardwareAccelerationType.rkmpp => true,
            _ => false
        };
}
