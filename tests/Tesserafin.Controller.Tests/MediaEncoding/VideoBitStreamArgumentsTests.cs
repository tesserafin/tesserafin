using Moq;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Model.Entities;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public class VideoBitStreamArgumentsTests
{
    [Theory]
    [InlineData("avc1", "4", " -bsf:v h264_mp4toannexb")]
    [InlineData("hevc", "4", " -bsf:v hevc_mp4toannexb")]
    [InlineData("h265", "0", "")]
    [InlineData("av1", "4", "")]
    [InlineData("vp9", "4", "")]
    public void GetFilters_WithoutMetadataRemoval(string codec, string nalLengthSize, string expected)
    {
        var video = new MediaStream { Codec = codec, NalLengthSize = nalLengthSize };

        Assert.Equal(expected, VideoBitStreamArguments.GetFilters(video, default));
    }

    [Theory]
    [InlineData("hevc", true, " -bsf:v hevc_mp4toannexb,hevc_metadata=remove_dovi=1")]
    [InlineData("hevc", false, " -bsf:v hevc_mp4toannexb,dovi_rpu=strip=1")]
    [InlineData("av1", true, " -bsf:v av1_metadata=remove_dovi=1")]
    [InlineData("av1", false, " -bsf:v dovi_rpu=strip=1")]
    public void GetFilters_PrefersNativeDolbyVisionRemoval(string codec, bool native, string expected)
    {
        var state = Job(codec, false);
        var encoder = new Mock<IMediaEncoder>();
        encoder.Setup(x => x.SupportsBitStreamFilterWithOption(BitStreamFilterOptionType.DoviRpuStrip)).Returns(true);
        var option = codec == "hevc" ? BitStreamFilterOptionType.HevcMetadataRemoveDovi : BitStreamFilterOptionType.Av1MetadataRemoveDovi;
        encoder.Setup(x => x.SupportsBitStreamFilterWithOption(option)).Returns(native);

        var removal = DynamicHdrMetadataRemoval.Resolve(state, encoder.Object);

        Assert.True(removal.RemovesDovi);
        Assert.Equal(expected, VideoBitStreamArguments.GetFilters(state.VideoStream, removal));
    }

    [Theory]
    [InlineData("hevc", BitStreamFilterOptionType.HevcMetadataRemoveHdr10Plus, " -bsf:v hevc_mp4toannexb,hevc_metadata=remove_hdr10plus=1")]
    [InlineData("av1", BitStreamFilterOptionType.Av1MetadataRemoveHdr10Plus, " -bsf:v av1_metadata=remove_hdr10plus=1")]
    public void GetFilters_RemovesHdr10PlusAndKeepsDolbyVision(string codec, BitStreamFilterOptionType option, string expected)
    {
        var state = Job(codec, true);
        var encoder = new Mock<IMediaEncoder>();
        Assert.False(DynamicHdrMetadataRemoval.Resolve(state, encoder.Object).Supported);
        encoder.Setup(x => x.SupportsBitStreamFilterWithOption(option)).Returns(true);

        var removal = DynamicHdrMetadataRemoval.Resolve(state, encoder.Object);

        Assert.True(removal.Supported);
        Assert.False(removal.RemovesDovi);
        Assert.Equal(expected, VideoBitStreamArguments.GetFilters(state.VideoStream, removal));
    }

    private static EncodingJobInfo Job(string codec, bool hdr10Plus)
        => new(TranscodingJobType.Hls)
        {
            BaseRequest = new BaseEncodingJobOptions { VideoRangeType = hdr10Plus ? "DOVI" : "HDR10" },
            VideoStream = new MediaStream
            {
                Type = MediaStreamType.Video,
                Codec = codec,
                DvProfile = hdr10Plus ? 8 : 7,
                RpuPresentFlag = 1,
                BlPresentFlag = 1,
                DvBlSignalCompatibilityId = hdr10Plus ? 1 : 6,
                Hdr10PlusPresentFlag = hdr10Plus,
            },
        };
}
