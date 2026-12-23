using System;
using Microsoft.Extensions.Logging.Abstractions;
using Tesserafin.MediaEncoding.Playback;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Model.MediaInfo;
using Tesserafin.Playback.Decision;
using Tesserafin.Playback.Engine;
using Tesserafin.Playback.Execution;
using Xunit;
using TranscodeReason = Tesserafin.Model.Session.TranscodeReason;

namespace Tesserafin.MediaEncoding.Tests.Playback;

/// <summary>
/// Which transcode plans a session executes, and how the executor's request is rendered from a session:
/// every encoding input comes from its plan, none from a client.
/// </summary>
public sealed class EnginePlanEncodingRequestTests
{
    private static readonly PlaybackConstraints _allowed = new(
        AllowDirectPlay: true,
        AllowDirectStream: true,
        AllowTranscoding: true,
        AllowVideoStreamCopy: true,
        AllowAudioStreamCopy: true,
        MaxBitrate: null,
        MaxAudioChannels: null,
        PreferredAudioStreamIndex: null,
        PreferredSubtitleStreamIndex: null,
        SubtitleMode: SubtitlePlaybackMode.None,
        PreferredSubtitleLanguages: [],
        AlwaysBurnInSubtitleWhenTranscoding: false,
        StartTimeTicks: 0);

    private static readonly PlaybackExecutionPlan _audioOnly = new(
        Method: PlaybackMethod.Transcode,
        SourceId: "film",
        Container: "mp4",
        Protocol: StreamingProtocol.Hls,
        VideoStreamIndex: 0,
        VideoCodec: "h264",
        VideoBitrate: null,
        Resolution: null,
        VideoRange: null,
        AudioStreamIndex: 1,
        AudioCodec: "aac",
        AudioBitrate: null,
        AudioChannels: 2,
        TotalBitrate: null,
        SubtitleStreamIndex: null,
        SubtitleDelivery: null,
        SubtitleFormat: null,
        Transforms: [TransformKind.RemuxContainer, TransformKind.CopyVideo, TransformKind.TranscodeAudio]);

    private static PlaybackExecutionPlan VideoOnly => _audioOnly with
    {
        AudioChannels = null,
        Transforms = [TransformKind.RemuxContainer, TransformKind.TranscodeVideo, TransformKind.CopyAudio],
    };

    [Fact]
    public void A_transcode_of_one_stream_or_both_to_h264_and_aac_over_hls_is_executable()
    {
        Assert.True(LocalMediaPlanner.IsExecutableTranscode(_audioOnly));
        Assert.True(LocalMediaPlanner.IsExecutableTranscode(VideoOnly));
        Assert.True(LocalMediaPlanner.IsExecutableTranscode(_audioOnly with { Transforms = [TransformKind.TranscodeVideo, TransformKind.TranscodeAudio, TransformKind.Downmix] }));
        Assert.True(LocalMediaPlanner.IsExecutableTranscode(_audioOnly with { Container = "ts" }));
        Assert.True(LocalMediaPlanner.IsExecutableTranscode(_audioOnly with
        {
            SubtitleStreamIndex = 2,
            SubtitleDelivery = SubtitleDeliveryMethod.External,
            SubtitleFormat = "vtt",
            Transforms = [.. _audioOnly.Transforms, TransformKind.ConvertSubtitle, TransformKind.ExtractSubtitle],
        }));
        Assert.True(LocalMediaPlanner.IsExecutableHlsOutput(_audioOnly));
        Assert.False(LocalMediaPlanner.IsExecutableRemux(_audioOnly));
    }

    [Fact]
    public void Tone_mapping_burn_in_another_target_codec_or_another_delivery_is_not_executable_from_here()
    {
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(VideoOnly with { Transforms = [.. VideoOnly.Transforms, TransformKind.Tonemap] }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(VideoOnly with { VideoRange = "SDR" }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(VideoOnly with { Transforms = [.. VideoOnly.Transforms, TransformKind.BurnInSubtitle] }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(VideoOnly with { SubtitleStreamIndex = 2, SubtitleDelivery = SubtitleDeliveryMethod.Burn }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(VideoOnly with { VideoCodec = "hevc" }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(_audioOnly with { AudioCodec = "mp3" }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(_audioOnly with { Protocol = StreamingProtocol.Http }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(_audioOnly with { Container = "mkv" }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(_audioOnly with { Method = PlaybackMethod.Remux }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(_audioOnly with { Transforms = [TransformKind.RemuxContainer, TransformKind.CopyVideo, TransformKind.CopyAudio] }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(_audioOnly with { VideoStreamIndex = null }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(null));
    }

    [Fact]
    public void A_transcode_records_what_the_client_does_not_support()
    {
        var plan = Plan(Browser(), Source("ac3"));

        Assert.Equal(PlaybackMethod.Transcode, plan.Execution.Method);
        Assert.Equal(TranscodeReason.ContainerNotSupported | TranscodeReason.AudioCodecNotSupported, plan.TranscodeReasons);

        // The dashboard shows them with the job.
        var session = Session(plan.Execution, Source("ac3"));
        Assert.Equal("ContainerNotSupported, AudioCodecNotSupported", EnginePlanEncodingRequest.Build(session with { Plan = plan }).TranscodeReasons);
        Assert.Null(EnginePlanEncodingRequest.Build(session).TranscodeReasons);
    }

    [Fact]
    public void A_browser_that_lists_av1_and_hevc_first_still_gets_an_h264_transcode_and_keeps_its_hevc_remux()
    {
        var chrome = Browser() with
        {
            OutputProfiles = [new PlaybackOutputProfile(MediaKind.Video, StreamingProtocol.Hls, "mp4", ["av1", "hevc", "h264"], ["aac"], null, null, null)],
        };

        var executable = LocalMediaPlanner.WithExecutableTargetsFirst(chrome);

        Assert.Equal(["h264", "av1", "hevc"], executable.OutputProfiles[0].VideoCodecs);
        Assert.Equal(["aac"], executable.OutputProfiles[0].AudioCodecs);
        Assert.Equal(chrome.Decode, executable.Decode);

        // MPEG-4 Part 2 is decoded by no browser: the video is encoded, to H.264, and the plan is
        // one the session's HLS route executes. Without the reordering it would be AV1, which it
        // does not, and the film would be refused.
        Assert.Equal(PlaybackMethod.Transcode, Plan(chrome, Source("aac", videoCodec: "mpeg4")).Execution.Method);
    }

    [Fact]
    public void Encoded_audio_takes_at_most_a_quarter_of_a_total_ceiling()
    {
        var plan = _audioOnly with { TotalBitrate = 200_000 };

        Assert.Equal(50_000, EnginePlanEncodingRequest.Build(Session(plan, Source("ac3"))).AudioBitRate);
        Assert.Equal(
            EnginePlanEncodingRequest.MinimumAudioBitrate,
            EnginePlanEncodingRequest.Build(Session(plan with { TotalBitrate = 64_000 }, Source("ac3"))).AudioBitRate);
    }

    [Fact]
    public void A_copied_stream_is_requested_as_a_copy_and_an_encoded_one_with_the_plans_codec()
    {
        var audio = EnginePlanEncodingRequest.Build(Session(_audioOnly, Source("ac3")));

        Assert.True(audio.BuiltFromRetainedPlan);
        Assert.Equal("film", audio.MediaSourceId);
        Assert.Equal("ps", audio.PlaySessionId);
        Assert.Equal("device", audio.DeviceId);
        Assert.Equal("mp4", audio.SegmentContainer);
        Assert.Equal(0, audio.VideoStreamIndex);
        Assert.Equal(1, audio.AudioStreamIndex);
        Assert.True(audio.AllowVideoStreamCopy);
        Assert.False(audio.AllowAudioStreamCopy);
        Assert.Equal("aac", audio.AudioCodec);
        Assert.Equal(2, audio.TranscodingMaxAudioChannels);
        Assert.Equal(EnginePlanEncodingRequest.DefaultAudioBitratePerChannelPair, audio.AudioBitRate);
        Assert.Null(audio.VideoBitRate);
        Assert.Null(audio.MaxWidth);

        var video = EnginePlanEncodingRequest.Build(Session(VideoOnly, Source("aac")));

        Assert.False(video.AllowVideoStreamCopy);
        Assert.True(video.AllowAudioStreamCopy);
        Assert.Equal("h264", video.VideoCodec);
        Assert.Null(video.AudioBitRate);
        Assert.Null(video.TranscodingMaxAudioChannels);
    }

    [Fact]
    public void Bitrate_and_resolution_ceilings_are_the_plans()
    {
        var plan = VideoOnly with { VideoBitrate = 4_000_000, TotalBitrate = 1_000_000, Resolution = new Resolution(1280, 720) };

        var request = EnginePlanEncodingRequest.Build(Session(plan, Source("aac", audioBitrate: 192_000)));

        // The copied audio's own bitrate is its share of the total; the video gets the rest, and
        // never more than its own ceiling.
        Assert.Equal(1_000_000 - 192_000, request.VideoBitRate);
        Assert.Equal(1280, request.MaxWidth);
        Assert.Equal(720, request.MaxHeight);

        var both = plan with
        {
            AudioBitrate = 96_000,
            VideoBitrate = 500_000,
            Transforms = [TransformKind.TranscodeVideo, TransformKind.TranscodeAudio],
        };
        var encoded = EnginePlanEncodingRequest.Build(Session(both, Source("ac3")));
        Assert.Equal(96_000, encoded.AudioBitRate);
        Assert.Equal(500_000, encoded.VideoBitRate);

        var starved = EnginePlanEncodingRequest.Build(Session(plan with { TotalBitrate = 150_000 }, Source("aac", audioBitrate: 192_000)));
        Assert.Equal(EnginePlanEncodingRequest.MinimumVideoBitrate, starved.VideoBitRate);
    }

    [Fact]
    public void An_audio_plan_renders_an_audio_only_request()
    {
        var plan = new PlaybackExecutionPlan(
            PlaybackMethod.Transcode,
            SourceId: "track",
            Container: "mp4",
            Protocol: StreamingProtocol.Hls,
            VideoStreamIndex: null,
            VideoCodec: null,
            VideoBitrate: null,
            Resolution: null,
            VideoRange: null,
            AudioStreamIndex: 0,
            AudioCodec: "aac",
            AudioBitrate: null,
            AudioChannels: 2,
            TotalBitrate: null,
            SubtitleStreamIndex: null,
            SubtitleDelivery: null,
            SubtitleFormat: null,
            Transforms: [TransformKind.RemuxContainer, TransformKind.TranscodeAudio]);

        var request = EnginePlanEncodingRequest.Build(Session(plan));

        // Not a VideoRequestDto: the executor reads that type as "the output has video".
        Assert.IsNotType<Tesserafin.Controller.Streaming.VideoRequestDto>(request);
        Assert.True(request.BuiltFromRetainedPlan);
        Assert.Null(request.VideoStreamIndex);
        Assert.Null(request.VideoCodec);
        Assert.Null(request.VideoBitRate);
        Assert.Equal(0, request.AudioStreamIndex);
        Assert.Equal("aac", request.AudioCodec);
        Assert.False(request.AllowAudioStreamCopy);
        Assert.False(request.EnableAutoStreamCopy);
        Assert.Equal(2, request.TranscodingMaxAudioChannels);
        Assert.Equal(EnginePlanEncodingRequest.DefaultAudioBitratePerChannelPair, request.AudioBitRate);
        Assert.IsType<Tesserafin.Controller.Streaming.VideoRequestDto>(EnginePlanEncodingRequest.Build(Session(_audioOnly, Source("ac3"))));

        // An audio remux names the copy itself: the executor does not weigh one for audio.
        var remux = EnginePlanEncodingRequest.Build(Session(plan with { Method = PlaybackMethod.Remux, Transforms = [TransformKind.RemuxContainer, TransformKind.CopyAudio] }));
        Assert.IsNotType<Tesserafin.Controller.Streaming.VideoRequestDto>(remux);
        Assert.Equal("copy", remux.AudioCodec);
        Assert.True(remux.AllowAudioStreamCopy);
        Assert.Null(remux.AudioBitRate);
        Assert.Null(remux.TranscodingMaxAudioChannels);
    }

    [Fact]
    public void A_burnt_in_subtitle_is_requested_as_an_encode_of_the_plans_stream()
    {
        var burn = VideoOnly with
        {
            SubtitleStreamIndex = 2,
            SubtitleFormat = "ass",
            SubtitleDelivery = SubtitleDeliveryMethod.Burn,
            Transforms = [TransformKind.RemuxContainer, TransformKind.TranscodeVideo, TransformKind.CopyAudio, TransformKind.BurnInSubtitle],
        };

        var request = EnginePlanEncodingRequest.Build(Session(burn, Source("aac")));

        Assert.Equal(2, request.SubtitleStreamIndex);
        Assert.Equal(Tesserafin.Model.Dlna.SubtitleDeliveryMethod.Encode, request.SubtitleMethod);
        Assert.False(request.AllowVideoStreamCopy);

        // Without a burn-in nothing is overlaid: the subtitle is the client's to fetch.
        var plain = EnginePlanEncodingRequest.Build(Session(VideoOnly, Source("aac")));
        Assert.Null(plain.SubtitleStreamIndex);
        Assert.Equal(Tesserafin.Model.Dlna.SubtitleDeliveryMethod.External, plain.SubtitleMethod);
    }

    [Fact]
    public void A_plan_the_session_route_does_not_execute_has_no_request()
    {
        Assert.Throws<ArgumentException>(() => EnginePlanEncodingRequest.Build(Session(_audioOnly with { Protocol = StreamingProtocol.Http })));
        Assert.Throws<ArgumentException>(() => EnginePlanEncodingRequest.Build(Session(_audioOnly with { Method = PlaybackMethod.DirectPlay, Transforms = [] })));
    }

    private static PlaybackPlan Plan(ClientCapabilities capabilities, MediaSourceInfo source)
    {
        var planner = new LocalMediaPlanner(new PlaybackEngine(), NullLogger<LocalMediaPlanner>.Instance, static () => false, static _ => false);
        var plan = planner.Plan(Request(capabilities, source), out _);
        Assert.NotNull(plan);
        return plan;
    }

    private static PlaybackSessionRequest Request(ClientCapabilities capabilities, params MediaSourceInfo[] sources)
        => new(MediaKind.Video, Guid.NewGuid(), Guid.NewGuid(), "device", sources, null, capabilities, _allowed);

    /// <summary>
    /// A session that executes the given plan. The executor never reads the decision behind it.
    /// </summary>
    private static PlaybackSession Session(PlaybackExecutionPlan plan, params MediaSourceInfo[] sources)
        => SampleSessions.Session(Request(Browser(), sources), SampleSessions.DirectPlay with { Execution = plan }, "ps");

    private static ClientCapabilities Browser()
        => new(
            new DecodeCapabilities(
                [new DecodeProfile(MediaKind.Video, ["mp4"], ["h264"], ["aac"])],
                [new VideoCodecCapability("h264", [], null, null, [], null, null)],
                [new AudioCodecCapability("aac", null, null, null, null)],
                [],
                true,
                false),
            [new PlaybackOutputProfile(MediaKind.Video, StreamingProtocol.Hls, "mp4", ["h264"], ["aac"], null, null, null)]);

    private static MediaSourceInfo Source(string audioCodec, int? audioBitrate = null, string videoCodec = "h264")
        => new()
        {
            Id = "film",
            Path = "film.mkv",
            Protocol = MediaProtocol.File,
            VideoType = VideoType.VideoFile,
            Container = "mkv",
            SupportsDirectStream = true,
            SupportsTranscoding = true,
            SupportsDirectPlay = true,
            DefaultAudioStreamIndex = 1,
            MediaStreams =
            [
                new MediaStream { Index = 0, Type = MediaStreamType.Video, Codec = videoCodec },
                new MediaStream { Index = 1, Type = MediaStreamType.Audio, Codec = audioCodec, Channels = 2, BitRate = audioBitrate, IsDefault = true },
            ],
        };
}
