using System;
using System.Runtime.InteropServices;
using Moq;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public sealed class VideoPipelineCapabilitiesTests
{
    private readonly Mock<IMediaEncoder> _encoder = new();

    public VideoPipelineCapabilitiesTests()
    {
        _encoder.SetupGet(x => x.EncoderVersion).Returns(new Version(7, 1, 1));
        _encoder.Setup(x => x.SupportsHwaccel(It.IsAny<string>())).Returns(true);
        _encoder.Setup(x => x.SupportsFilter(It.IsAny<string>())).Returns(true);
        _encoder.Setup(x => x.SupportsFilterWithOption(It.IsAny<FilterOptionType>())).Returns(true);
        _encoder.SetupGet(x => x.HardwareVideo).Returns(HardwareVideoSupport.Everything);
    }

    [Fact]
    public void Qsv_NativeDecoderFollowsHostAndRequiresQsvSupport()
    {
        var linux = Host(OSPlatform.Linux);
        var windows = Host(OSPlatform.Windows);
        const HardwareAccelerationType device = HardwareAccelerationType.qsv;

        Assert.Equal(DecoderBackend.Vaapi, linux.Decoder(device, "hevc", false));
        Assert.Equal(DecoderBackend.D3d11, windows.Decoder(device, "hevc", false));
        Assert.Equal(DecoderBackend.Software, Host(OSPlatform.OSX).Decoder(device, "hevc", false));
        _encoder.Setup(x => x.SupportsHwaccel("qsv")).Returns(false);
        Assert.Equal(DecoderBackend.Software, windows.Decoder(device, "hevc", false));
        Assert.False(linux.SupportsPipeline(device, "hevc"));
    }

    [Theory]
    [InlineData(HardwareAccelerationType.vaapi, "procamp_vaapi")]
    [InlineData(HardwareAccelerationType.qsv, "scale_opencl")]
    [InlineData(HardwareAccelerationType.nvenc, "alphasrc")]
    [InlineData(HardwareAccelerationType.rkmpp, "scale_opencl")]
    public void MissingFilter_AllowsDecodeWithCopyBack(HardwareAccelerationType device, string missing)
    {
        var linux = Host(OSPlatform.Linux);
        var decoder = linux.Decoder(device, "hevc", true);
        Assert.NotEqual(DecoderBackend.Software, decoder);
        Assert.True(linux.SupportsSurface(device, Stream("hevc"), new EncodingOptions(), DecoderBackend.Vaapi));

        _encoder.Setup(x => x.SupportsFilter(missing)).Returns(false);

        Assert.Equal(decoder, linux.Decoder(device, "hevc", true));
        Assert.False(linux.SupportsSurface(device, Stream("hevc"), new EncodingOptions(), DecoderBackend.Vaapi));
        Assert.False(linux.SupportsPipeline(device, "hevc"));
    }

    [Theory]
    [InlineData(HardwareAccelerationType.nvenc, nameof(DecoderBackend.Cuda), true, false, true)]
    [InlineData(HardwareAccelerationType.nvenc, nameof(DecoderBackend.Cuda), false, true, false)]
    [InlineData(HardwareAccelerationType.vaapi, nameof(DecoderBackend.Vaapi), true, false, true)]
    [InlineData(HardwareAccelerationType.vaapi, nameof(DecoderBackend.Vaapi), false, true, false)] // no Intel driver here
    [InlineData(HardwareAccelerationType.qsv, nameof(DecoderBackend.Vaapi), false, true, true)]
    [InlineData(HardwareAccelerationType.qsv, nameof(DecoderBackend.Software), false, true, false)] // the video processor reads the card
    [InlineData(HardwareAccelerationType.rkmpp, nameof(DecoderBackend.Rkmpp), false, true, false)]
    public void HdrLeavesACardThatWasNotSeenToConvertIt(HardwareAccelerationType device, string decoderName, bool gpu, bool intelVpp, bool stays)
    {
        _encoder.SetupGet(x => x.HardwareVideo).Returns(HardwareVideoSupport.Everything with { ToneMapping = new ToneMappingSupport(gpu, false, intelVpp, false) });
        var linux = Host(OSPlatform.Linux);
        var decoder = Enum.Parse<DecoderBackend>(decoderName);
        var options = new EncodingOptions { HardwareAccelerationType = device };

        Assert.True(linux.KeepsSurface(device, Stream("hevc"), options, decoder));
        Assert.Equal(stays, linux.KeepsSurface(device, Stream("hevc", hdr: true), options, decoder));
        Assert.Equal(stays, linux.SupportsSurface(device, Stream("hevc", hdr: true), options, decoder));
    }

    [Fact]
    public void HdrOnAmdNeedsVulkanOnceItIsShared()
    {
        _encoder.SetupGet(x => x.IsVaapiDeviceAmd).Returns(true);
        _encoder.SetupGet(x => x.HardwareVideo).Returns(HardwareVideoSupport.Everything with { ToneMapping = new ToneMappingSupport(true, false, false, false) });
        var linux = Host(OSPlatform.Linux);
        var options = new EncodingOptions { HardwareAccelerationType = HardwareAccelerationType.vaapi };
        Assert.True(linux.KeepsSurface(options.HardwareAccelerationType, Stream("hevc", hdr: true), options, DecoderBackend.Vaapi));

        _encoder.SetupGet(x => x.IsVaapiDeviceSupportVulkanDrmInterop).Returns(true);
        Assert.False(linux.KeepsSurface(options.HardwareAccelerationType, Stream("hevc", hdr: true), options, DecoderBackend.Vaapi));
    }

    [Fact]
    public void Vaapi_RejectsMpeg4AndRequiresVulkanInteropOnSupportedKernels()
    {
        var linux = Host(OSPlatform.Linux, "5.15");
        Assert.False(linux.SupportsPipeline(HardwareAccelerationType.vaapi, "MPEG4"));
        Assert.False(linux.AmdVulkanInterop);
        _encoder.SetupGet(x => x.IsVaapiDeviceSupportVulkanDrmInterop).Returns(true);
        Assert.True(linux.AmdVulkanInterop);
        Assert.False(Host(OSPlatform.Linux, "5.14").AmdVulkanInterop);
        _encoder.Setup(x => x.SupportsFilterWithOption(FilterOptionType.OverlayVulkanFrameSync)).Returns(false);
        Assert.False(linux.AmdVulkanInterop);
    }

    [Theory]
    [InlineData("5.17", false)]
    [InlineData("5.18", true)]
    [InlineData("6.0.17", true)]
    [InlineData("6.0.18", false)]
    [InlineData("6.1.3", true)]
    [InlineData("6.1.4", false)]
    public void I915Workaround_OnlyAppliesToAffectedLinuxKernels(string version, bool expected)
    {
        Assert.Equal(expected, Host(OSPlatform.Linux, version).AffectedByI915Hang);
        Assert.False(Host(OSPlatform.Windows, version).AffectedByI915Hang);
    }

    [Fact]
    public void VideoToolbox_RequiresAv1ProbeAndWorkingSurfaceVersion()
    {
        const HardwareAccelerationType device = HardwareAccelerationType.videotoolbox;
        var mac = Host(OSPlatform.OSX, "14.6");
        Assert.Equal(DecoderBackend.Software, mac.Decoder(device, "av1", false));
        _encoder.SetupGet(x => x.IsVideoToolboxAv1DecodeAvailable).Returns(true);
        Assert.Equal(DecoderBackend.VideoToolbox, mac.Decoder(device, "av1", false));
        Assert.True(mac.SupportsSurface(device, Stream("av1"), new EncodingOptions(), DecoderBackend.VideoToolbox));
        _encoder.SetupGet(x => x.EncoderVersion).Returns(new Version(7, 0, 0));
        Assert.False(mac.SupportsSurface(device, Stream("av1"), new EncodingOptions(), DecoderBackend.VideoToolbox));
        Assert.True(mac.SupportsPipeline(device, "av1"));
        Assert.False(Host(OSPlatform.Linux).SupportsPipeline(device, "av1"));
    }

    [Fact]
    public void Qsv_VppIsIndependentOfGpuToneMappingAndUsesTheWindowsVersionGate()
    {
        var (_, state, options, _) = QsvPipelineCharacterizationTests.Create(new("vpp", Hdr: true));
        _encoder.SetupGet(x => x.HardwareVideo).Returns(new HardwareVideoSupport { ToneMapping = new ToneMappingSupport(false, false, true, false) });
        var windows = Host(OSPlatform.Windows);
        _encoder.SetupGet(x => x.EncoderVersion).Returns(new Version(7, 0, 0));
        var old = windows.ToneMapping(state.VideoStream, options, DecoderBackend.D3d11);
        Assert.False(old.IntelVpp);
        Assert.False(old.Gpu);
        Assert.True(Host(OSPlatform.Linux).ToneMapping(state.VideoStream, options, DecoderBackend.Vaapi).IntelVpp);
        _encoder.SetupGet(x => x.EncoderVersion).Returns(new Version(7, 0, 1));
        Assert.True(windows.ToneMapping(state.VideoStream, options, DecoderBackend.D3d11).IntelVpp);
    }

    [Fact]
    public void DolbyVision_RockchipRequiresHevcAndRpuSupport()
    {
        var signal = new VideoSignal(VideoRange.HDR, VideoRangeType.DOVI, 10, true);
        Assert.False(signal.SupportsGpu(DecoderBackend.Rkmpp, new Version(7, 1, 0)));
        Assert.True(signal.SupportsGpu(DecoderBackend.Rkmpp, new Version(7, 1, 1)));
        Assert.False((signal with { Hevc = false }).SupportsGpu(DecoderBackend.Rkmpp, new Version(7, 1, 1)));
        Assert.True(signal.SupportsGpu(DecoderBackend.Software, null));
        Assert.False(signal.SupportsNativeVideoToolbox);
    }

    [Theory]
    [InlineData(VideoRangeType.HDR10, 10, true, true, true)]
    [InlineData(VideoRangeType.HDR10Plus, 12, true, true, false)]
    [InlineData(VideoRangeType.DOVIWithELHDR10Plus, 10, true, true, true)]
    [InlineData(VideoRangeType.HLG, 10, false, true, true)]
    [InlineData(VideoRangeType.HDR10, 8, false, false, false)]
    public void NativeToneMapping_UsesSignalTypeAndDepth(VideoRangeType type, int depth, bool intel, bool apple, bool vulkan)
    {
        var signal = new VideoSignal(VideoRange.HDR, type, depth, true);
        Assert.Equal(intel, signal.SupportsIntelVpp);
        Assert.Equal(apple, signal.SupportsNativeVideoToolbox);
        Assert.Equal(vulkan, signal.SupportsVulkan);
        Assert.False((signal with { Range = VideoRange.SDR }).IsHdr);
    }

    private VideoPipelineCapabilities Host(OSPlatform platform, string version = "6.2")
        => new(_encoder.Object, platform, Version.Parse(version), Architecture.X64);

    private static MediaStream Stream(string codec, bool hdr = false) => new()
    {
        Type = MediaStreamType.Video,
        Codec = codec,
        BitDepth = hdr ? 10 : 8,
        PixelFormat = hdr ? "yuv420p10le" : "yuv420p",
        ColorTransfer = hdr ? "smpte2084" : "bt709",
        ColorPrimaries = hdr ? "bt2020" : "bt709",
    };
}
