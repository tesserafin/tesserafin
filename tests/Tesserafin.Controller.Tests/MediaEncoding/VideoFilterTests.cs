using System;
using Tesserafin.Controller.MediaEncoding.Filters;
using Tesserafin.Model.Entities;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public sealed class VideoFilterTests
{
    [Theory]
    [InlineData(null, 1080)]
    [InlineData(1920, null)]
    [InlineData(0, 0)]
    [InlineData(1, 1080)]
    public void MissingGeometry_KeepsFormatWithoutInventingDimensions(int? width, int? height)
    {
        var geometry = VideoGeometry.Resolve(width, height, null, null, null, null);

        Assert.False(geometry.Resizes);
        Assert.False(geometry.SupportsRatio(8));
        Assert.Empty(geometry.Scale("scale_cuda", string.Empty));
        Assert.Equal("scale_cuda=format=nv12", geometry.Scale("scale_cuda", "nv12"));
        Assert.Empty(geometry.GraphicalSubtitle(720, 576));
        Assert.Empty(geometry.AlphaSource(0, 25));
        Assert.Equal("libplacebo=upscaler=none:downscaler=none:format=bgra", default(VideoToneMapping).Libplacebo(geometry, false));
    }

    [Fact]
    public void ExplicitSizeWithoutSource_RoundsToEvenAndKeepsRotationLocalToTheScaler()
    {
        var geometry = VideoGeometry.Resolve(null, null, 1921, 1081, null, null);

        Assert.Equal("vpp_qsv=w=1080:h=1920:format=p010", geometry.Scale("vpp_qsv", "p010", true));
        Assert.Equal("scale,scale=1920:1080:fast_bilinear", geometry.GraphicalSubtitle(3840, 2160));
        Assert.Contains("pad=max(", geometry.GraphicalSubtitle(720, 576), StringComparison.Ordinal);
        Assert.Equal("alphasrc=s=1920x1080:r=25:start='0'", geometry.AlphaSource(null, null));
        Assert.False(geometry.SupportsRatio(8));
    }

    [Fact]
    public void Scaling_RespectsHardwareLimitAndBothAxesOfTheRatio()
    {
        var geometry = VideoGeometry.Resolve(8192, 4320, null, null, null, null);
        Assert.Equal("scale_vaapi=w=4096:h=2160", geometry.Scale("scale_vaapi", string.Empty));
        Assert.True(geometry.SupportsRatio(2));
        Assert.False(VideoGeometry.Resolve(1920, 1080, 240, 134, null, null).SupportsRatio(8));
        Assert.True(VideoGeometry.Resolve(1920, 1080, 240, 136, null, null).SupportsRatio(8));
        Assert.False(VideoGeometry.Resolve(1920, 1080, null, null, 3840, 2160).Resizes);
    }

    [Theory]
    [InlineData(TonemappingMode.max, "5.1.2", TonemappingMode.auto)]
    [InlineData(TonemappingMode.rgb, "5.1.3", TonemappingMode.rgb)]
    [InlineData(TonemappingMode.itp, "7.0.0", TonemappingMode.auto)]
    [InlineData(TonemappingMode.lum, "7.0.1", TonemappingMode.lum)]
    public void ToneMapping_OnlyEmitsModesSupportedByFfmpeg(TonemappingMode requested, string version, TonemappingMode expected)
        => Assert.Equal(expected, VideoToneMapping.SupportedMode(requested, Version.Parse(version)));

    [Fact]
    public void ToneMapping_UsesBackendSpecificAlgorithmAndRangeSyntax()
    {
        var tone = new VideoToneMapping(TonemappingAlgorithm.bt2390, TonemappingMode.lum, TonemappingRange.pc, 100, 0.25, 0.5);
        var geometry = VideoGeometry.Resolve(1920, 1080, null, null, 1280, null);

        Assert.Equal(
            "tonemap_cuda=format=yuv420p:p=bt709:t=bt709:m=bt709:tonemap=bt2390:peak=100:desat=0.25:tonemap_mode=lum:param=0.5:range=pc",
            tone.Render("tonemap_cuda", "yuv420p"));
        Assert.Equal(
            "libplacebo=upscaler=none:downscaler=none:w=1280:h=720:format=bgra:tonemapping=bt.2390:peak_detect=0:color_primaries=bt709:color_trc=bt709:colorspace=bt709:range=pc",
            tone.Libplacebo(geometry, true));
    }

    [Theory]
    [InlineData(-100, 10, "procamp_vaapi=b=-100:c=10,")]
    [InlineData(100, 1, "procamp_vaapi=b=100,")]
    [InlineData(0, 1.5, "procamp_vaapi=c=1.5,")]
    [InlineData(-101, 11, "")]
    public void Vaapi_OnlyRendersValidPictureAdjustments(double brightness, double contrast, string expected)
        => Assert.Equal(
            expected + "tonemap_vaapi=format=nv12:p=bt709:t=bt709:m=bt709:extra_hw_frames=32",
            VideoProcAmp.Resolve(brightness, contrast).VaapiToneMap());

    [Theory]
    [InlineData(true, 30.0, true)]
    [InlineData(true, 30.01, false)]
    [InlineData(true, null, false)]
    [InlineData(false, 25.0, false)]
    public void Deinterlacing_UsesFieldRateOnlyWhenRequestedAndSupported(bool enabled, double? fps, bool expected)
    {
        var plan = new VideoDeinterlacing(VideoDeinterlacing.UseDoubleRate(enabled, fps), true);

        Assert.Equal(expected ? "deinterlace_vaapi=rate=field" : "deinterlace_vaapi=rate=frame", plan.Vaapi());
        Assert.Equal(expected ? "bwdif_opencl=1:-1:0" : "bwdif_opencl=0:-1:0", plan.OpenCl());
        Assert.Equal(expected ? "bwdif_videotoolbox=1:-1:0" : "bwdif_videotoolbox=0:-1:0", plan.VideoToolbox());
    }
}
