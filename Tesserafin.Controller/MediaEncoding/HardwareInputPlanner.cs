using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Tesserafin.Controller.MediaEncoding.Filters;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Resolves the decoder and device once for each FFmpeg invocation.</summary>
internal sealed class HardwareInputPlanner
{
    private static readonly Version MinimumImplicitHwaccel = new(6, 0);
    private static readonly Version MinimumVaapiVendorId = new(7, 0, 1);
    private readonly IMediaEncoder _mediaEncoder;
    private readonly VideoPipelineCapabilities _hardware;

    internal HardwareInputPlanner(IMediaEncoder mediaEncoder, VideoPipelineCapabilities hardware)
    {
        _mediaEncoder = mediaEncoder;
        _hardware = hardware;
    }

    internal VideoInputPlan Plan(EncodingJobInfo state, EncodingOptions options, bool allowHardwareEncoding = true)
    {
        if (!state.IsVideoRequest)
        {
            return new VideoInputPlan("copy");
        }

        var encoder = VideoEncoderSelection.Select(state, options, _mediaEncoder, allowHardwareEncoding);
        if (EncodingHelper.IsCopyCodec(encoder.Name))
        {
            return new VideoInputPlan(encoder.Name);
        }

        var decoder = SelectDecoder(state, options);
        var device = decoder.IsSoftware && encoder.Device == HardwareAccelerationType.none
            ? null
            : CaptureHardwareDevice(state, options, decoder);
        return new VideoInputPlan(encoder.Name, device is null ? default : decoder, device);
    }

    internal static string? QsvRenderNode(EncodingOptions options)
    {
        var node = string.IsNullOrEmpty(options.QsvDevice) ? options.VaapiDevice : options.QsvDevice;
        return File.Exists(node) ? node : null;
    }

    internal static VideoGeometry SourceGeometry(EncodingJobInfo state)
    {
        var request = state.BaseRequest;
        return VideoGeometry.Resolve(state.VideoStream?.Width, state.VideoStream?.Height, request.Width, request.Height, request.MaxWidth, request.MaxHeight);
    }

    internal HardwareDecoderPlan SelectDecoder(EncodingJobInfo state, EncodingOptions options)
    {
        var stream = state.VideoStream;
        var device = options.HardwareAccelerationType;
        if (stream is null || state.MediaSource is null || EncodingHelper.IsCopyCodec(state.OutputVideoCodec)
            || state.VideoType is not (VideoType.VideoFile or VideoType.Iso or VideoType.Dvd or VideoType.BluRay)
            || device == HardwareAccelerationType.none)
        {
            return default;
        }

        var codec = HardwareDecoderSelector.CanonicalCodec(stream.Codec);
        if (codec is null || !options.HardwareDecodingCodecs.Contains(codec, StringComparer.OrdinalIgnoreCase))
        {
            return default;
        }

        var depth = VideoSignal.BitDepth(stream);
        if (!HardwareDecoderSelector.SupportsFormat(
            device,
            codec,
            stream.PixelFormat,
            depth,
            stream.Profile,
            _hardware.AppleSilicon,
            _hardware.AppleHi10P)
            || !AllowsDecoderDepth(state, options, codec, depth))
        {
            return default;
        }

        var geometry = device == HardwareAccelerationType.rkmpp ? SourceGeometry(state) : default;
        var backend = _hardware.Decoder(
            device,
            codec,
            options.PreferSystemNativeHwDecoder,
            geometry.SupportsRatio(16));
        if (backend == DecoderBackend.Software)
        {
            return default;
        }

        var surface = _hardware.SupportsSurface(device, stream, options);
        var named = HardwareDecoderSelector.NamedDecoder(backend, codec, options.EnableEnhancedNvdecDecoder);
        return HardwareDecoderSelector.Select(
            backend,
            codec,
            depth,
            surface,
            rotated: (stream.Rotation ?? 0) != 0,
            baseline: string.Equals(stream.Profile, "baseline", StringComparison.OrdinalIgnoreCase),
            enhancedNvdec: options.EnableEnhancedNvdecDecoder,
            modernFfmpeg: _mediaEncoder.EncoderVersion >= MinimumImplicitHwaccel,
            allowAfbc: backend == DecoderBackend.Rkmpp && surface && geometry.SupportsRatio(8),
            namedDecoder: named is not null && _mediaEncoder.SupportsDecoder(named) ? named : null);
    }

    private bool AllowsDecoderDepth(EncodingJobInfo state, EncodingOptions options, string codec, int depth)
    {
        if (options.HardwareAccelerationType == HardwareAccelerationType.videotoolbox)
        {
            return true;
        }

        if (codec == "hevc" && VideoSignal.IsHevcRangeExtension(state.VideoStream))
        {
            return (depth > 10 || options.EnableDecodingColorDepth10HevcRext)
                && (depth != 12 || options.EnableDecodingColorDepth12HevcRext)
                && (options.HardwareAccelerationType != HardwareAccelerationType.vaapi || _hardware.VaapiDriver == HardwareDevicePlan.VaapiDriver.IntelIhd);
        }

        return depth != 10 || codec switch
        {
            "hevc" => options.EnableDecodingColorDepth10Hevc,
            "vp9" => options.EnableDecodingColorDepth10Vp9,
            _ => true
        };
    }

    private HardwareDevicePlan? CaptureHardwareDevice(EncodingJobInfo state, EncodingOptions options, HardwareDecoderPlan decoder)
    {
        switch (options.HardwareAccelerationType)
        {
            case HardwareAccelerationType.vaapi when _hardware.Vaapi:
                return CaptureVaapiDevice(state, options, decoder);
            case HardwareAccelerationType.qsv when _hardware.Qsv:
                var openCl = (_hardware.Vaapi || _hardware.D3d11)
                    && _hardware.OpenCl && _hardware.ToneMapping(state.VideoStream, options, decoder.Backend).Gpu;
                if (_hardware.Linux)
                {
                    return new HardwareDevicePlan.QsvLinux(
                        QsvRenderNode(options),
                        _mediaEncoder.EncoderVersion >= MinimumVaapiVendorId,
                        openCl);
                }

                return new HardwareDevicePlan.QsvWindows(
                    int.TryParse(options.QsvDevice, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ? Math.Max(0, index) : null,
                    openCl);
            case HardwareAccelerationType.nvenc when _hardware.Cuda:
                return new HardwareDevicePlan.Cuda();
            case HardwareAccelerationType.amf when _hardware.D3d11:
                return new HardwareDevicePlan.Amf(_hardware.OpenCl);
            case HardwareAccelerationType.videotoolbox when _hardware.VideoToolbox:
                return new HardwareDevicePlan.VideoToolbox();
            case HardwareAccelerationType.rkmpp when _hardware.Rkmpp:
                return new HardwareDevicePlan.Rkmpp(decoder.IsSoftware && _hardware.OpenCl && _hardware.ToneMapping(state.VideoStream, options, decoder.Backend).Gpu);
            default:
                return null;
        }
    }

    private HardwareDevicePlan? CaptureVaapiDevice(EncodingJobInfo state, EncodingOptions options, HardwareDecoderPlan decoder)
    {
        var driver = _hardware.VaapiDriver;
        if (driver == HardwareDevicePlan.VaapiDriver.Amd && _hardware.AmdVulkanInterop)
        {
            return new HardwareDevicePlan.AmdVulkan(options.VaapiDevice ?? "/dev/dri/renderD128");
        }

        var intel = driver is HardwareDevicePlan.VaapiDriver.IntelIhd or HardwareDevicePlan.VaapiDriver.IntelI965;
        return new HardwareDevicePlan.Vaapi(
            File.Exists(options.VaapiDevice) ? options.VaapiDevice : null,
            driver,
            (!intel || decoder.IsSoftware) && _hardware.OpenCl && _hardware.ToneMapping(state.VideoStream, options, decoder.Backend).Gpu);
    }
}
