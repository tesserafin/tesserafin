using Tesserafin.Controller.MediaEncoding.Filters;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public sealed class VideoFilterGraphTests
{
    [Theory]
    [InlineData(true, "yadif,scale=1280:720,fps=25")]
    [InlineData(false, "fps=25,scale=1280:720")]
    public void RateConversion_FollowsDeinterlacingWhenActive(bool deinterlace, string expected)
    {
        var filters = VideoFilterGraph.Render(
            ([deinterlace ? "yadif" : string.Empty, "scale=1280:720"], [], []),
            25,
            deinterlace,
            null,
            null,
            false);
        Assert.Equal($" -vf \"{expected}\"", filters);
    }

    [Theory]
    [InlineData(false, "[0:3]")]
    [InlineData(true, "[1:3]")]
    public void GraphicalOverlay_BindsTheSelectedVideoAndSubtitleInputs(bool external, string pad)
    {
        var filters = VideoFilterGraph.Render((["scale_vaapi"], ["scale"], ["overlay_vaapi"]), null, false, 2, 3, external);
        Assert.Equal($" -filter_complex \"{pad}scale[sub];[0:2]scale_vaapi[main];[main][sub]overlay_vaapi\"", filters);
    }

    [Fact]
    public void TextOverlay_GeneratesItsOwnSourceWithoutAnInputPad()
    {
        var filters = VideoFilterGraph.Render(([], ["alphasrc", "subtitles"], ["overlay"]), null, false, 0, null, true);
        Assert.Equal(" -filter_complex \"alphasrc,subtitles[sub];[0:0][sub]overlay\"", filters);
    }

    [Theory]
    [InlineData(true, "ARIB-STD-B67", "bt2020:color_trc=arib-std-b67:colorspace=bt2020nc")]
    [InlineData(true, null, "bt2020:color_trc=smpte2084:colorspace=bt2020nc")]
    [InlineData(false, "arib-std-b67", "bt709:color_trc=bt709:colorspace=bt709")]
    public void ColorProperties_SelectHlgPqOrSdr(bool toneMap, string? transfer, string expected)
        => Assert.Equal("setparams=color_primaries=" + expected, VideoFilterGraph.ColorProperties(transfer, toneMap));
}
