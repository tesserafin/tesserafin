using System;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.IO;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;
using Xunit;
using IConfiguration = Microsoft.Extensions.Configuration.IConfiguration;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public sealed class HardwareDecoderSelectorTests
{
    [Theory]
    [InlineData(HardwareAccelerationType.vaapi, "hevc", "yuv422p12le", true)]
    [InlineData(HardwareAccelerationType.qsv, "H265", "YUV444P12LE", true)]
    [InlineData(HardwareAccelerationType.nvenc, "hevc", "yuv422p10le", false)]
    [InlineData(HardwareAccelerationType.nvenc, "hevc", "yuv444p10le", true)]
    [InlineData(HardwareAccelerationType.amf, "vp8", "yuv420p", false)]
    [InlineData(HardwareAccelerationType.amf, "av1", "yuv420p10le", true)]
    [InlineData(HardwareAccelerationType.amf, "hevc", "yuv420p12le", false)]
    [InlineData(HardwareAccelerationType.rkmpp, "mpeg1video", "yuvj420p", true)]
    [InlineData(HardwareAccelerationType.rkmpp, "vc1", "yuv420p", false)]
    [InlineData(HardwareAccelerationType.videotoolbox, "mpeg2video", "yuv420p", false)]
    [InlineData(HardwareAccelerationType.videotoolbox, "av1", "yuv420p12le", true)]
    [InlineData(HardwareAccelerationType.videotoolbox, "av1", "yuv444p12le", false)]
    [InlineData(HardwareAccelerationType.qsv, "avc", "rgb24", false)]
    [InlineData(HardwareAccelerationType.qsv, "vp9", null, false)]
    public void Formats_AreSpecificToCodecAndDevice(HardwareAccelerationType type, string codec, string? format, bool supported)
    {
        var canonical = HardwareDecoderSelector.CanonicalCodec(codec)!;
        Assert.Equal(supported, HardwareDecoderSelector.SupportsFormat(type, canonical, format, 8, null, false, false));
    }

    [Fact]
    public void AppleHi10P_RequiresBothSiliconAndOperatingSystemSupport()
    {
        const HardwareAccelerationType vt = HardwareAccelerationType.videotoolbox;
        Assert.False(HardwareDecoderSelector.SupportsFormat(vt, "h264", "yuv420p10le", 10, null, false, true));
        Assert.False(HardwareDecoderSelector.SupportsFormat(vt, "h264", "yuv420p10le", 10, null, true, false));
        Assert.True(HardwareDecoderSelector.SupportsFormat(vt, "h264", "yuv420p10le", 10, null, true, true));
        Assert.False(HardwareDecoderSelector.SupportsFormat(HardwareAccelerationType.qsv, "h264", "yuv420p", 8, "High 4:2:2", false, false));
    }

    [Fact]
    public void Rkmpp_RequiresSurfaceForTenBitsAndExcludesAv1FromAfbc()
    {
        static HardwareDecoderPlan Select(string codec, bool surface, bool scale) =>
            HardwareDecoderSelector.Select(DecoderBackend.Rkmpp, codec, 10, surface, false, false, true, scale);
        Assert.True(Select("hevc", false, true).IsSoftware);
        Assert.False(Select("av1", true, true).Afbc);
        Assert.False(Select("hevc", true, false).Afbc);
        Assert.Equal(" -hwaccel rkmpp -hwaccel_output_format drm_prime -noautorotate -afbc rga", HardwareDecoderRenderer.Render(Select("hevc", true, true)));
    }

    [Fact]
    public void NativeRoutes_KeepRotationProfileAndThreadOptionsInOrder()
    {
        var d3d = HardwareDecoderSelector.Select(DecoderBackend.D3d11, "h264", 8, true, true, true, true, false);
        Assert.Equal(" -hwaccel d3d11va -hwaccel_output_format d3d11 -noautorotate -display_rotation 0 -hwaccel_flags +allow_profile_mismatch -threads 2", HardwareDecoderRenderer.Render(d3d));
        var vt = HardwareDecoderSelector.Select(DecoderBackend.VideoToolbox, "hevc", 10, false, true, false, true, false);
        Assert.Equal(" -hwaccel videotoolbox -noautorotate -display_rotation 0", HardwareDecoderRenderer.Render(vt));
        var vaapi = HardwareDecoderSelector.Select(DecoderBackend.Vaapi, "av1", 8, false, true, false, false, false);
        Assert.Equal(" -hwaccel vaapi -c:v av1", HardwareDecoderRenderer.Render(vaapi));
    }

    [Theory]
    [InlineData("vp9", "yuv420p10le")]
    [InlineData("hevc", "yuv420p10le")]
    [InlineData("hevc", "yuv444p10le")]
    [InlineData("hevc", "yuv422p12le")]
    public void ACardThatDecodesEightBitsIsNotTakenToDecodeMore(string codec, string format)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsWindows(), "QSV requires Linux or Windows.");
        var helper = CreateHelper(out var encoder);
        var state = EncodingHelperHevcMain10Tests.State(null, null);
        state.VideoStream.Codec = codec;
        state.VideoStream.PixelFormat = format;
        // The depth that the file declares can be wrong: the pixel format is what the card receives.
        state.VideoStream.BitDepth = 8;
        var options = new EncodingOptions { HardwareAccelerationType = HardwareAccelerationType.qsv };

        encoder.SetupGet(m => m.HardwareVideo).Returns(new HardwareVideoSupport { Inputs = [codec + "/yuv420p"] });
        Assert.True(helper.Hardware.SelectDecoder(state, options).IsSoftware);

        encoder.SetupGet(m => m.HardwareVideo).Returns(new HardwareVideoSupport { Inputs = [codec + "/" + format] });
        Assert.False(helper.Hardware.SelectDecoder(state, options).IsSoftware);
    }

    [Fact]
    public void Qsv_DecodesWithTheHostAndHonorsCopy()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsWindows(), "QSV requires Linux or Windows.");
        var helper = CreateHelper(out var encoder);
        var state = EncodingHelperHevcMain10Tests.State(null, null);
        state.VideoStream.Codec = "mpeg2video";
        state.VideoStream.PixelFormat = "yuv420p";
        state.VideoStream.BitDepth = 8;
        var options = new EncodingOptions { HardwareAccelerationType = HardwareAccelerationType.qsv };
        Assert.Equal(OperatingSystem.IsLinux() ? DecoderBackend.Vaapi : DecoderBackend.D3d11, helper.Hardware.SelectDecoder(state, options).Backend);
        encoder.Setup(m => m.SupportsHwaccel(It.IsAny<string>())).Returns(false);
        Assert.True(helper.Hardware.SelectDecoder(state, options).IsSoftware);
        encoder.Setup(m => m.SupportsHwaccel(It.IsAny<string>())).Returns(true);
        state.OutputVideoCodec = "copy";
        Assert.True(helper.Hardware.SelectDecoder(state, options).IsSoftware);
    }

    [Fact]
    public void Nvdec_UsesVersionSpecificFlags()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsWindows(), "NVDEC requires Linux or Windows.");
        var helper = CreateHelper(out var encoder);
        var state = EncodingHelperHevcMain10Tests.State(null, null);
        state.VideoStream.Codec = "av1";
        var options = new EncodingOptions { HardwareAccelerationType = HardwareAccelerationType.nvenc };
        const string Prefix = " -hwaccel cuda -hwaccel_output_format cuda -noautorotate";
        Assert.Equal(Prefix + " -hwaccel_flags +unsafe_output -threads 1", HardwareDecoderRenderer.Render(helper.Hardware.SelectDecoder(state, options)));
        encoder.SetupGet(m => m.EncoderVersion).Returns(new Version(5, 1));
        Assert.Equal(Prefix + " -threads 1 -c:v av1", HardwareDecoderRenderer.Render(helper.Hardware.SelectDecoder(state, options)));
        encoder.SetupGet(m => m.HardwareVideo).Returns(default(HardwareVideoSupport));
        Assert.Empty(HardwareDecoderRenderer.Render(helper.Hardware.SelectDecoder(state, options)));
    }

    private static EncodingHelper CreateHelper(out Mock<IMediaEncoder> encoder)
    {
        encoder = new Mock<IMediaEncoder>();
        encoder.SetupGet(m => m.EncoderVersion).Returns(new Version(7, 1));
        encoder.Setup(m => m.SupportsHwaccel(It.IsAny<string>())).Returns(true);
        encoder.Setup(m => m.SupportsFilter(It.IsAny<string>())).Returns(true);
        encoder.Setup(m => m.SupportsFilterWithOption(It.IsAny<FilterOptionType>())).Returns(true);
        encoder.SetupGet(m => m.HardwareVideo).Returns(HardwareVideoSupport.Everything);
        return new EncodingHelper(
            Mock.Of<IApplicationPaths>(),
            encoder.Object,
            Mock.Of<ISubtitleEncoder>(),
            Mock.Of<IConfiguration>(),
            Mock.Of<IConfigurationManager>(),
            Mock.Of<IPathManager>());
    }
}
