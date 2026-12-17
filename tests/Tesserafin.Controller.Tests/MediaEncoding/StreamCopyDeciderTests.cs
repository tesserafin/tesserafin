using System.Collections.Generic;
using Moq;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Streaming;
using Tesserafin.Data;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Model.MediaInfo;
using Tesserafin.Model.Session;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding;

/// <summary>
/// Whether a job copies its source streams or encodes them.
/// </summary>
public sealed class StreamCopyDeciderTests
{
    [Fact]
    public void Apply_MatchingSource_CopiesBothStreams()
    {
        var state = State(Hevc(), "aac");

        StreamCopyDecider.Apply(state, new EncodingOptions(), Encoder().Object);

        Assert.Equal("copy", state.OutputVideoCodec);
        Assert.Equal("copy", state.OutputAudioCodec);
    }

    [Fact]
    public void Apply_Hdr10SourceForAnSdrOnlyClient_EncodesVideo()
    {
        var state = State(Hevc(), "aac", rangeTypes: "SDR");

        StreamCopyDecider.Apply(state, new EncodingOptions(), Encoder().Object);

        Assert.Equal("hevc", state.OutputVideoCodec);
    }

    [Theory]
    [InlineData(true, "copy")]
    [InlineData(false, "hevc")]
    public void Apply_DolbyVisionWithEnhancementLayerForAnHdr10Client_CopiesOnlyIfTheRpuCanBeStripped(bool canStrip, string expected)
    {
        var video = Hevc();
        video.DvProfile = 7;
        video.RpuPresentFlag = 1;
        video.BlPresentFlag = 1;
        video.DvBlSignalCompatibilityId = 6;
        var encoder = Encoder();
        encoder.Setup(x => x.SupportsBitStreamFilterWithOption(BitStreamFilterOptionType.DoviRpuStrip)).Returns(canStrip);
        var state = State(video, "aac", rangeTypes: "SDR,HDR10");

        StreamCopyDecider.Apply(state, new EncodingOptions(), encoder.Object);

        Assert.Equal(expected, state.OutputVideoCodec);
    }

    [Fact]
    public void Apply_UnsupportedAudioCodec_EncodesAudioAndReportsOnlyTheCodec()
    {
        var state = State(Hevc(), "opus");
        state.BaseRequest.AudioSampleRate = 22050;

        StreamCopyDecider.Apply(state, new EncodingOptions(), Encoder().Object);

        Assert.Equal("opus", state.OutputAudioCodec);
        Assert.Equal(TranscodeReason.AudioCodecNotSupported, state.TranscodeReasons & (TranscodeReason.AudioCodecNotSupported | TranscodeReason.AudioSampleRateNotSupported));
    }

    [Fact]
    public void Apply_HlsVideoEncodeWithTranscodeAudioSeek_EncodesAudioToo()
    {
        var state = State(Hevc(), "aac", rangeTypes: "SDR");

        StreamCopyDecider.Apply(state, new EncodingOptions { HlsAudioSeekStrategy = HlsAudioSeekStrategy.TranscodeAudio }, Encoder().Object);

        Assert.Equal("hevc", state.OutputVideoCodec);
        Assert.Equal("aac", state.OutputAudioCodec);
    }

    [Fact]
    public void Apply_UserWhoMayNotTranscode_CopiesEvenAnIncompatibleSource()
    {
        var user = new User("viewer", "provider", "reset");
        user.AddDefaultPermissions();
        user.SetPermission(PermissionKind.EnableVideoPlaybackTranscoding, false);
        user.SetPermission(PermissionKind.EnableAudioPlaybackTranscoding, false);
        var state = State(Hevc(), "opus", rangeTypes: "SDR");
        state.User = user;

        StreamCopyDecider.Apply(state, new EncodingOptions(), Encoder().Object);

        Assert.Equal("copy", state.OutputVideoCodec);
        Assert.Equal("copy", state.OutputAudioCodec);
    }

    private static MediaStream Hevc()
        => new() { Index = 0, Type = MediaStreamType.Video, Codec = "hevc", ColorTransfer = "smpte2084", ColorPrimaries = "bt2020", Width = 3840, Height = 2160 };

    private static StreamState State(MediaStream video, string audioCodec, string rangeTypes = "SDR,HDR10")
    {
        var audio = new MediaStream { Index = 1, Type = MediaStreamType.Audio, Codec = "aac", Channels = 2, SampleRate = 48000 };

        return new StreamState(Mock.Of<IMediaSourceManager>(), TranscodingJobType.Hls, Mock.Of<ITranscodeManager>())
        {
            MediaSource = new MediaSourceInfo
            {
                Container = "mkv",
                MediaStreams = new List<MediaStream> { video, audio },
            },
            VideoStream = video,
            AudioStream = audio,
            OutputVideoCodec = "hevc",
            OutputAudioCodec = audioCodec,
            SupportedVideoCodecs = ["hevc"],
            SupportedAudioCodecs = [audioCodec],
            Request = new VideoRequestDto { VideoRangeType = rangeTypes },
            IsVideoRequest = true,
            IsInputVideo = true,
        };
    }

    private static Mock<IMediaEncoder> Encoder() => new();
}
