using System;
using System.Globalization;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public sealed class VideoQualityRendererTests
{
    [Theory]
    [InlineData("H264", "h264_qsv", "Constrained Baseline", "55", " -preset veryfast -profile:v:0 baseline -level 51")]
    [InlineData("h264", "h264_rkmpp", "Progressive High", "41", " -profile:v:0 high -level 41")]
    [InlineData("h264", "h264_amf", "Constrained High", "40", " -quality speed -profile:v:0 constrained_high -level 40")]
    [InlineData("h264", "h264_videotoolbox", "Extended", "40", " -prio_speed 1 -profile:v:0 main -level 40")]
    [InlineData("h264", "H264_VAAPI", "Baseline", "41", " -profile:v:0 constrained_baseline")]
    [InlineData("h264", "h264_nvenc", "High 10", "41", " -preset p1 -profile:v:0 high")]
    [InlineData("h264", "h264_v4l2m2m", "High", "41", " -level 41")]
    [InlineData("h264", "h264_qsv", "Unknown", "NaN", " -preset veryfast")]
    [InlineData("h265", "hevc_qsv", "Main 10", "153", " -preset veryfast -profile:v:0 main -level 50")]
    [InlineData("av1", "av1_qsv", "Professional", "16", " -preset veryfast -profile:v:0 main -level 53")]
    [InlineData("av1", "libsvtav1", "High", "4", " -preset 10 -profile:v:0 main -level 30")]
    [InlineData("av1", "av1_nvenc", "Main", "8", " -preset p1")]
    public void QualityArguments_RespectBackendLimits(string codec, string encoder, string profile, string level, string expected)
    {
        var helper = EncodingHelperHevcMain10Tests.CreateHelper(true);
        var state = EncodingHelperHevcMain10Tests.State(profile, null);
        state.OutputVideoCodec = codec;
        state.OutputVideoBitrate = null;
        state.BaseRequest.Level = level;
        Assert.Equal(expected, helper.GetVideoQualityParam(state, new VideoInputPlan(encoder), new EncodingOptions()));
    }

    [Fact]
    public void HevcQsv_FormatsFractionalLevelAndRateWithInvariantCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-BE");
            var helper = EncodingHelperHevcMain10Tests.CreateHelper(true);
            var state = EncodingHelperHevcMain10Tests.State("main", null);
            state.BaseRequest.Level = "121";
            state.BaseRequest.Framerate = 23.5f;
            state.OutputVideoBitrate = null;
            var expected = " -preset veryfast -r 23.5 -profile:v:0 main -level " + (121d / 3).ToString(CultureInfo.InvariantCulture);
            Assert.Equal(expected, helper.GetVideoQualityParam(state, new VideoInputPlan("hevc_qsv"), new EncodingOptions()));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void IntelVaapi_OrdersLowPowerAndDriverFlagsAroundQuality()
    {
        var rate = new VideoRateControlPlan("H264_VAAPI", EncoderPreset.medium, 0, null, false, false, true);
        var plan = new VideoQualityPlan(rate, true, false, 24, "main", "41", false, true);
        Assert.Equal(" -low_power 1 -r 24 -profile:v:0 main -level 41 -sei -a53_cc", VideoQualityRenderer.Render(plan));
    }

    [Fact]
    public void X265_UltrafastSkipsAdditionalTuningAndExplicitLevel()
    {
        var helper = EncodingHelperHevcMain10Tests.CreateHelper(true);
        var state = EncodingHelperHevcMain10Tests.State("main10", 10);
        state.BaseRequest.Level = "150";
        var args = helper.GetVideoQualityParam(state, new VideoInputPlan("libx265"), new EncodingOptions { EncoderPreset = EncoderPreset.ultrafast });
        Assert.Contains(" -profile:v:0 main10 -x265-params:0 no-scenecut=1:no-open-gop=1:no-info=1", args, StringComparison.Ordinal);
        Assert.DoesNotContain("subme", args, StringComparison.Ordinal);
        Assert.DoesNotContain(" -level ", args, StringComparison.Ordinal);
    }
}
