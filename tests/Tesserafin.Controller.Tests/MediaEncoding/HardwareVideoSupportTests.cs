using Tesserafin.Controller.MediaEncoding;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public sealed class HardwareVideoSupportTests
{
    [Fact]
    public void ACardThatWasNotTriedOnlyEncodesH264()
    {
        HardwareVideoSupport nothing = default;

        Assert.False(nothing.CanDecode("h264", "yuv420p"));
        Assert.True(nothing.CanEncode("h264"));
        Assert.False(nothing.CanEncode("hevc"));
        Assert.False(nothing.CanEncode("av1"));
        Assert.False(nothing.ToneMapping.Any);
    }

    [Theory]
    [InlineData("hevc", "yuv420p", true)]
    [InlineData("hevc", "yuvj420p", true)] // the same samples, with the full range
    [InlineData("hevc", "yuv420p10le", false)]
    [InlineData("hevc", null, false)]
    [InlineData("vp9", "yuv420p", false)]
    [InlineData("mpeg2video", "yuv420p", true)]
    [InlineData("vc1", "yuv420p", true)] // there is no sample of it: judged by MPEG-2
    public void DecodingIsProvenForACodecAndADepth(string codec, string? pixelFormat, bool expected)
    {
        var card = new HardwareVideoSupport { Inputs = ["hevc/yuv420p", "mpeg2video/yuv420p"] };

        Assert.Equal(expected, card.CanDecode(codec, pixelFormat));
    }

    [Fact]
    public void ResultsAddUp()
    {
        var card = default(HardwareVideoSupport)
            .With(new HardwareVideoSupport { Inputs = ["vp9/yuv420p"] })
            .With(new HardwareVideoSupport { Outputs = ["hevc"] })
            .With(new HardwareVideoSupport { ToneMapping = new ToneMappingSupport(false, true, false, false) })
            .With(new HardwareVideoSupport { Inputs = ["hevc/yuv420p10le"] });

        Assert.True(card.CanDecode("vp9", "yuv420p"));
        Assert.True(card.CanDecode("HEVC", "yuv420p10le"));
        Assert.True(card.CanEncode("hevc"));
        Assert.False(card.CanEncode("av1"));
        Assert.Equal(new ToneMappingSupport(false, true, false, false), card.ToneMapping);
    }
}
