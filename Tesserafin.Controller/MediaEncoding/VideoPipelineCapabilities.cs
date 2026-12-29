using System;
using System.Runtime.InteropServices;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// Per-stream requirements after startup has selected a device. Read the encoder's current
/// probes on demand so a refreshed build or driver is visible to the next playback.
/// </summary>
internal sealed class VideoPipelineCapabilities(IMediaEncoder encoder, OSPlatform platform, Version osVersion, Architecture architecture, HardwareVideoSupport? assumed = null)
{
    /// <summary>Gets what the card was seen to do, or what a trial assumes in order to find out.</summary>
    internal HardwareVideoSupport Video => assumed ?? encoder.HardwareVideo;

    internal bool Linux => platform == OSPlatform.Linux;

    internal bool Windows => platform == OSPlatform.Windows;

    internal bool MacOS => platform == OSPlatform.OSX;

    internal bool AppleSilicon => MacOS && architecture == Architecture.Arm64;

    internal bool AppleHi10P => MacOS && osVersion >= new Version(14, 6);

    internal HardwareDevicePlan.VaapiDriver VaapiDriver => encoder.IsVaapiDeviceInteliHD ? HardwareDevicePlan.VaapiDriver.IntelIhd
        : encoder.IsVaapiDeviceInteli965 ? HardwareDevicePlan.VaapiDriver.IntelI965
        : encoder.IsVaapiDeviceAmd ? HardwareDevicePlan.VaapiDriver.Amd
        : HardwareDevicePlan.VaapiDriver.Other;

    internal bool Qsv => (Linux || Windows) && encoder.SupportsHwaccel("qsv");

    internal bool D3d11 => Windows && encoder.SupportsHwaccel("d3d11va");

    internal bool Vaapi => Linux && encoder.SupportsHwaccel("vaapi");

    internal bool VideoToolbox => MacOS && encoder.SupportsHwaccel("videotoolbox");

    internal bool Rkmpp => Linux && encoder.SupportsHwaccel("rkmpp");

    internal bool AlphaSource => encoder.SupportsFilter("alphasrc");

    internal bool VideoToolboxSurface => encoder.EncoderVersion >= new Version(7, 0, 1);

    internal bool QsvVppToneMap => !Windows || encoder.EncoderVersion >= new Version(7, 0, 1);

    internal bool OpenCl => encoder.SupportsHwaccel("opencl")
        && encoder.SupportsFilter("scale_opencl")
        && encoder.SupportsFilterWithOption(FilterOptionType.TonemapOpenclBt2390)
        && encoder.SupportsFilterWithOption(FilterOptionType.OverlayOpenclFrameSync);

    internal bool Cuda => (Linux || Windows) && encoder.SupportsHwaccel("cuda")
        && encoder.SupportsFilterWithOption(FilterOptionType.ScaleCudaFormat)
        && encoder.SupportsFilter("yadif_cuda")
        && encoder.SupportsFilter("overlay_cuda")
        && encoder.SupportsFilter("hwupload_cuda");

    internal bool VaapiFilters => Vaapi && encoder.SupportsHwaccel("drm")
        && encoder.SupportsFilter("scale_vaapi")
        && encoder.SupportsFilter("deinterlace_vaapi")
        && encoder.SupportsFilter("tonemap_vaapi")
        && encoder.SupportsFilter("procamp_vaapi")
        && encoder.SupportsFilterWithOption(FilterOptionType.OverlayVaapiFrameSync)
        && encoder.SupportsFilter("transpose_vaapi")
        && encoder.SupportsFilter("hwupload_vaapi");

    internal bool RkmppFilters => Rkmpp && encoder.SupportsFilter("scale_rkrga")
        && encoder.SupportsFilter("vpp_rkrga")
        && encoder.SupportsFilter("overlay_rkrga");

    internal bool VideoToolboxFilters => VideoToolbox && encoder.SupportsFilter("yadif_videotoolbox")
        && encoder.SupportsFilter("overlay_videotoolbox")
        && encoder.SupportsFilter("tonemap_videotoolbox")
        && encoder.SupportsFilter("scale_vt");

    internal bool AmdVulkanInterop => Linux && osVersion >= new Version(5, 15)
        && encoder.IsVaapiDeviceSupportVulkanDrmInterop
        && encoder.SupportsHwaccel("vulkan")
        && encoder.SupportsFilter("libplacebo")
        && encoder.SupportsFilter("scale_vulkan")
        && encoder.SupportsFilterWithOption(FilterOptionType.OverlayVulkanFrameSync)
        && encoder.SupportsFilter("transpose_vulkan")
        && encoder.SupportsFilter("flip_vulkan");

    // Linux i915 hang with OpenCL tone mapping (intel/media-driver#1456).
    internal bool AffectedByI915Hang => Linux && osVersion >= new Version(5, 18)
        && osVersion <= new Version(6, 1, 3)
        && !(osVersion.Major == 6 && osVersion.Minor == 0 && osVersion >= new Version(6, 0, 18));

    internal static VideoPipelineCapabilities Current(IMediaEncoder encoder)
    {
        var platform = OperatingSystem.IsLinux() ? OSPlatform.Linux
            : OperatingSystem.IsWindows() ? OSPlatform.Windows
            : OperatingSystem.IsMacOS() ? OSPlatform.OSX : default;
        return new VideoPipelineCapabilities(encoder, platform, Environment.OSVersion.Version, RuntimeInformation.OSArchitecture);
    }

    internal VideoPipelineCapabilities Assuming(HardwareVideoSupport video)
        => new(encoder, platform, osVersion, architecture, video);

    // VA-API rejects MPEG-4 Part 2 with an unknown profile.
    internal bool SupportsVaapiInput(string? codec)
        => Vaapi && !string.Equals(codec, "mpeg4", StringComparison.OrdinalIgnoreCase);

    internal bool SupportsSoftwareToneMapping(VideoSignal signal) => signal.IsHdr && encoder.SupportsFilter("tonemapx");

    internal ToneMappingSupport ToneMapping(MediaStream? stream, EncodingOptions options, DecoderBackend decoder)
    {
        var signal = VideoSignal.From(stream);
        var proven = Video.ToneMapping;
        return new ToneMappingSupport(
            proven.Gpu && signal.SupportsGpu(decoder, encoder.EncoderVersion),
            proven.Vulkan && signal.SupportsVulkan,
            proven.IntelVpp && signal.SupportsIntelVpp && (options.HardwareAccelerationType != HardwareAccelerationType.qsv || QsvVppToneMap),
            proven.NativeVideoToolbox && signal.SupportsNativeVideoToolbox);
    }

    // A decoder may still run with frames copied back to memory when a filter is missing.
    internal bool SupportsPipeline(HardwareAccelerationType device, string? codec)
        => AlphaSource && device switch
        {
            HardwareAccelerationType.qsv => Qsv && (SupportsVaapiInput(codec) || D3d11) && OpenCl,
            HardwareAccelerationType.vaapi => SupportsVaapiInput(codec) && VaapiFilters && OpenCl,
            HardwareAccelerationType.nvenc => Cuda,
            HardwareAccelerationType.amf => D3d11 && OpenCl,
            HardwareAccelerationType.videotoolbox => VideoToolboxFilters,
            HardwareAccelerationType.rkmpp => RkmppFilters && OpenCl,
            _ => false
        };

    // HDR that the card does not convert leaves it for the software chain (tonemapx): kept on the
    // card, it would come out grey. Every CUDA filter but tonemap_cuda is in upstream FFmpeg.
    internal bool KeepsSurface(HardwareAccelerationType device, MediaStream? stream, EncodingOptions options, DecoderBackend decoder)
    {
        if (!SupportsPipeline(device, stream?.Codec))
        {
            return false;
        }

        if (!VideoSignal.From(stream).IsHdr)
        {
            return true;
        }

        var tone = ToneMapping(stream, options, decoder);
        return device switch
        {
            HardwareAccelerationType.vaapi when VaapiDriver == HardwareDevicePlan.VaapiDriver.Amd && AmdVulkanInterop => tone.Vulkan,
            HardwareAccelerationType.vaapi when VaapiDriver == HardwareDevicePlan.VaapiDriver.IntelIhd => tone.Gpu || (tone.IntelVpp && decoder != DecoderBackend.Software),
            HardwareAccelerationType.qsv => tone.Gpu || (tone.IntelVpp && decoder != DecoderBackend.Software),
            HardwareAccelerationType.videotoolbox => tone.Gpu || tone.NativeVideoToolbox,
            _ => tone.Gpu
        };
    }

    internal bool SupportsSurface(HardwareAccelerationType device, MediaStream? stream, EncodingOptions options, DecoderBackend decoder)
        => KeepsSurface(device, stream, options, decoder)
            && (device != HardwareAccelerationType.videotoolbox || VideoToolboxSurface);

    internal DecoderBackend Decoder(HardwareAccelerationType device, string codec, bool scaleSupported) => device switch
    {
        HardwareAccelerationType.qsv when !Qsv => DecoderBackend.Software,
        HardwareAccelerationType.qsv or HardwareAccelerationType.amf when D3d11 => DecoderBackend.D3d11,
        HardwareAccelerationType.qsv or HardwareAccelerationType.vaapi when SupportsVaapiInput(codec) => DecoderBackend.Vaapi,
        HardwareAccelerationType.nvenc when Cuda => DecoderBackend.Cuda,
        HardwareAccelerationType.videotoolbox when VideoToolbox && (codec != "av1" || encoder.IsVideoToolboxAv1DecodeAvailable) => DecoderBackend.VideoToolbox,
        HardwareAccelerationType.rkmpp when scaleSupported && RkmppFilters => DecoderBackend.Rkmpp,
        _ => DecoderBackend.Software
    };
}
