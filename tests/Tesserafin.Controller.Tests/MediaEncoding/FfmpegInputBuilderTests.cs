using System;
using Microsoft.Extensions.Configuration;
using Moq;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Streaming;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dlna;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Xunit;
using IConfigurationManager = Tesserafin.Common.Configuration.IConfigurationManager;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public sealed class FfmpegInputBuilderTests
{
    private readonly Mock<IMediaEncoder> _encoder = new();
    private readonly FfmpegInputBuilder _builder;

    public FfmpegInputBuilderTests()
    {
        _encoder.Setup(x => x.GetInputPathArgument(It.IsAny<EncodingJobInfo>())).Returns("movie.mkv");
        var config = new Mock<IConfiguration>();
        config.SetupGet(x => x["FFmpeg:analyzeduration"]).Returns("1000");
        config.SetupGet(x => x["FFmpeg:probesize"]).Returns("512");
        _builder = new FfmpegInputBuilder(_encoder.Object, config.Object, Mock.Of<IConfigurationManager>());
    }

    [Theory]
    [InlineData(10, 105000000L)]
    [InlineData(59, 550000000L)]
    public void HlsRemux_SeeksAllInputsOncePerTrackAndOnlyProbesVideoAndSubtitles(int seconds, long expectedTicks)
    {
        var state = new EncodingJobInfo(TranscodingJobType.Hls)
        {
            IsVideoRequest = true,
            BaseRequest = new VideoRequestDto { StartTimeTicks = seconds * TimeSpan.TicksPerSecond },
            RunTimeTicks = TimeSpan.TicksPerMinute,
            MediaSource = new MediaSourceInfo { AnalyzeDurationMs = 3000000 },
            OutputVideoCodec = "copy",
            SubtitleDeliveryMethod = SubtitleDeliveryMethod.Embed,
            SubtitleStream = new MediaStream { IsExternal = true, Path = "movie.srt" },
            AudioStream = new MediaStream { IsExternal = true, Path = "audio.flac" }
        };
        _encoder.Setup(x => x.GetTimeParameter(expectedTicks)).Returns("position");

        var input = _builder.Build(state, new EncodingOptions(), FfmpegArguments.Empty, true);

        const string probe = "-analyzeduration 3000000000 -probesize 512";
        Assert.Equal(
            probe + " -ss position -fflags +genpts -i movie.mkv " + probe + " -ss position -i file:\"movie.srt\" -ss position -i \"audio.flac\"",
            input.ArgumentLine);
        _encoder.Verify(x => x.GetTimeParameter(It.IsAny<long>()), Times.Once);
    }

    [Theory]
    [InlineData("4.4", "")]
    [InlineData("6.0", " -readrate 10")]
    [InlineData("7.1", " -readrate 10 -readrate_initial_burst 60")]
    [InlineData("8.0", " -readrate 10 -readrate_initial_burst 60 -readrate_catchup 1000")]
    public void CopiedVideo_IsReadAtALimitedSpeed_AfterTheFirstMinute(string version, string expected)
    {
        _encoder.SetupGet(x => x.EncoderVersion).Returns(Version.Parse(version));
        var state = new EncodingJobInfo(TranscodingJobType.Hls)
        {
            IsVideoRequest = true,
            BaseRequest = new VideoRequestDto(),
            MediaSource = new MediaSourceInfo(),
            VideoStream = new MediaStream(),
            OutputVideoCodec = "copy"
        };

        var input = _builder.Build(state, new EncodingOptions(), FfmpegArguments.Empty, true);

        Assert.Equal($"-analyzeduration 1000 -probesize 512{expected} -fflags +genpts -i movie.mkv", input.ArgumentLine);
    }

    [Theory]
    [InlineData(VideoEncoderUsage.ImageExtraction, "-i movie.mkv")]
    [InlineData(VideoEncoderUsage.Transcode, "-analyzeduration 1000 -probesize 512 -i movie.mkv")]
    public void ProbeDefaults_AreScopedToPlayback(VideoEncoderUsage usage, string expected)
    {
        var state = new EncodingJobInfo(TranscodingJobType.Progressive)
        {
            EncoderUsage = usage,
            BaseRequest = new VideoRequestDto(),
            MediaSource = new MediaSourceInfo()
        };

        var input = _builder.Build(state, new EncodingOptions(), FfmpegArguments.Empty, true);

        Assert.Equal(expected, input.ArgumentLine);
    }
}
