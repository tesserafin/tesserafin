using System;
using Tesserafin.Controller.MediaEncoding.Filters;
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
        Assert.Equal("libplacebo=upscaler=none:downscaler=none:format=bgra", VideoToneMapping.Libplacebo(geometry, false, false));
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

    [Fact]
    public void ToneMapping_UsesBackendSpecificAlgorithmAndRangeSyntax()
    {
        var geometry = VideoGeometry.Resolve(1920, 1080, null, null, 1280, null);

        Assert.Equal(
            "tonemap_cuda=format=yuv420p:p=bt709:t=bt709:m=bt709:tonemap=bt2390:peak=100:desat=0:range=pc",
            VideoToneMapping.Render("tonemap_cuda", "yuv420p", true));
        Assert.Equal(
            "libplacebo=upscaler=none:downscaler=none:w=1280:h=720:format=bgra:tonemapping=bt.2390:peak_detect=0:color_primaries=bt709:color_trc=bt709:colorspace=bt709:range=pc",
            VideoToneMapping.Libplacebo(geometry, true, true));
    }
}
