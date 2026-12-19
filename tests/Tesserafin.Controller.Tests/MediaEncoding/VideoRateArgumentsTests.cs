using Moq;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Model.Dlna;
using Tesserafin.Model.Entities;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding
{
    public class VideoRateArgumentsTests
    {
        private const string ForcedKeyFrames = " -force_key_frames:0 \"expr:gte(t,n_forced*6)\"";
        private const string Gop = " -g:v:0 144 -keyint_min:v:0 144";

        private static EncodingJobInfo CreateState(float? realFrameRate = 24f, float? referenceFrameRate = null)
            => new EncodingJobInfo(TranscodingJobType.Hls)
            {
                VideoStream = new MediaStream
                {
                    Type = MediaStreamType.Video,
                    RealFrameRate = realFrameRate,
                    AverageFrameRate = referenceFrameRate
                },
                BaseRequest = new BaseEncodingJobOptions()
            };

        private static IMediaEncoder CreateEncoder(bool amdVaapi = false)
        {
            var mediaEncoder = new Mock<IMediaEncoder>();
            mediaEncoder.SetupGet(e => e.IsVaapiDeviceAmd).Returns(amdVaapi);
            return mediaEncoder.Object;
        }

        [Theory]
        [InlineData("h264_nvenc", Gop)] // cannot force keyframes: GOP only
        [InlineData("libsvtav1", Gop)]
        [InlineData("libx264", ForcedKeyFrames + " -sc_threshold:v:0 0")]
        [InlineData("hevc_vaapi", ForcedKeyFrames)]
        [InlineData("h264_videotoolbox", ForcedKeyFrames + Gop)]
        public void HlsKeyFrames_FollowTheEncoderFamily(string encoder, string expected)
            => Assert.Equal(expected, VideoRateArguments.GetHlsKeyFrameArguments(CreateState(), encoder, 6, CreateEncoder()));

        [Fact]
        public void HlsKeyFrames_WithoutAFramerate_HaveNoGop()
            => Assert.Equal(string.Empty, VideoRateArguments.GetHlsKeyFrameArguments(CreateState(realFrameRate: null), "h264_qsv", 6, CreateEncoder()));

        [Fact]
        public void HlsKeyFrames_OnAmdHevcVaapi_ExtractExtradata()
            => Assert.Equal(
                ForcedKeyFrames + " -flags:v -global_header -bsf:v extract_extradata=remove=0",
                VideoRateArguments.GetHlsKeyFrameArguments(CreateState(), "hevc_vaapi", 6, CreateEncoder(amdVaapi: true)));

        [Fact]
        public void Framerate_RequestedValueWins()
        {
            var state = CreateState(referenceFrameRate: 60f);
            state.BaseRequest.Framerate = 25;
            state.BaseRequest.MaxFramerate = 30;

            Assert.Equal(25d, VideoRateArguments.GetFramerate(state));
        }

        [Theory]
        [InlineData(60f, 30f, 30f)] // the source exceeds the ceiling
        [InlineData(24f, 30f, null)] // the source is under it: keep the source's
        [InlineData(60f, null, null)]
        public void Framerate_CapsAtTheRequestedCeiling(float sourceRate, float? maxFramerate, float? expected)
        {
            var state = CreateState(referenceFrameRate: sourceRate);
            state.BaseRequest.MaxFramerate = maxFramerate;

            Assert.Equal(expected, (float?)VideoRateArguments.GetFramerate(state));
        }

        [Theory]
        [InlineData(10_000_000, "h264", "h264", 10_000_000)]
        [InlineData(10_000_000, "hevc", "h264", 16_666_667)] // HEVC is 40 % more efficient
        [InlineData(10_000_000, "h264", "hevc", 10_000_000)] // never scaled below the source
        [InlineData(400_000, "h264", "h264", 1_600_000)] // low bitrates are lifted
        [InlineData(40_000_000, "av1", "h264", 40_000_000)] // high bitrates are left alone
        public void ScaleBitrate_FollowsCodecEfficiency(int bitrate, string input, string output, int expected)
            => Assert.Equal(expected, VideoRateArguments.ScaleBitrate(bitrate, input, output));
    }
}
