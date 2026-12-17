using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Model.Entities;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public sealed class VideoRateControlRendererTests
{
    [Theory]
    [InlineData("LIBX264", " -preset medium -crf 23 -maxrate 5000 -bufsize 10000")]
    [InlineData("LIBX265", " -preset medium -crf 28 -maxrate 5000 -bufsize 10000")]
    [InlineData("LIBSVTAV1", " -preset 8 -b:v 5000 -bufsize 10000")]
    [InlineData("H264_NVENC", " -preset p4 -b:v 5000 -maxrate 5000 -bufsize 10000")]
    [InlineData("AV1_QSV", " -preset medium -b:v 5000 -maxrate 5001 -rc_init_occupancy 10000 -bufsize 20000")]
    [InlineData("HEVC_AMF", " -quality balanced -header_insertion_mode gop -gops_per_idr 1 -rc cbr -qmin 0 -qmax 32 -b:v 5000 -maxrate 5000 -bufsize 10000")]
    [InlineData("AV1_AMF", " -quality balanced -header_insertion_mode gop -b:v 5000 -maxrate 5000 -bufsize 10000")]
    [InlineData("H264_VIDEOTOOLBOX", " -prio_speed 0 -b:v 5000 -qmin -1 -qmax -1")]
    [InlineData("HEVC_RKMPP", " -b:v 5000 -maxrate 5000 -bufsize 10000")]
    public void Render_OrdersPresetBeforeRateControl(string encoder, string expected)
    {
        var plan = new VideoRateControlPlan(encoder, EncoderPreset.medium, 52, 5000, false, false, false);
        Assert.Equal(expected, VideoRateControlRenderer.Render(plan));
    }

    [Fact]
    public void Qsv_RespectsMinimumStrictBufferAndIntegerLimits()
    {
        var plan = new VideoRateControlPlan("H264_QSV", EncoderPreset.ultrafast, 0, 100, true, false, false);
        Assert.Equal(" -preset veryfast -mbbrc 1 -b:v 1000 -maxrate 1001 -rc_init_occupancy 1000 -bufsize 2000", VideoRateControlRenderer.Render(plan));
        Assert.Equal(
            " -preset veryfast -mbbrc 1 -b:v 2147483647 -maxrate 2147483647 -rc_init_occupancy 2147483647 -bufsize 2147483647",
            VideoRateControlRenderer.Render(plan with { Bitrate = int.MaxValue, StrictQsvBuffer = false }));
    }

    [Fact]
    public void Vaapi_UsesDriverSpecificControlsOnlyWithApplicableInputs()
    {
        var plan = new VideoRateControlPlan("HEVC_VAAPI", EncoderPreset.fast, 0, 0, true, true, false);
        Assert.Equal(" -compression_level 5", VideoRateControlRenderer.Render(plan));
        Assert.Equal(" -compression_level 5 -rc_mode VBR -b:v 100 -maxrate 100 -bufsize 200", VideoRateControlRenderer.Render(plan with { Bitrate = 100 }));
        Assert.Equal(" -rc_mode CBR -b:v 100 -maxrate 100 -bufsize 200", VideoRateControlRenderer.Render(plan with { Bitrate = 100, IntelIhd = false, IntelI965 = true }));
    }

    [Fact]
    public void Software_PreservesExplicitCrfWithoutBitrate()
    {
        var plan = new VideoRateControlPlan("LIBX265", EncoderPreset.auto, 0, null, false, false, false);
        Assert.Equal(" -preset veryfast -crf 0", VideoRateControlRenderer.Render(plan));
        Assert.Equal(" -preset veryfast -crf 51", VideoRateControlRenderer.Render(plan with { Crf = 51 }));
    }
}
