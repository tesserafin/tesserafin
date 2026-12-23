using System;
using System.Linq;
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
/// What a session is planned as, for the sources of an item and what a client declares: a direct play, a
/// remux, a transcode, or a refusal with its reason.
/// </summary>
public sealed class LocalMediaPlannerTests
{
    private static readonly PlaybackConstraints _declared = new(
        AllowDirectPlay: true,
        AllowDirectStream: true,
        AllowTranscoding: true,
        AllowVideoStreamCopy: true,
        AllowAudioStreamCopy: true,
        MaxBitrate: null,
        MaxAudioChannels: null,
        PreferredAudioStreamIndex: null,
        PreferredSubtitleStreamIndex: null,
        SubtitleMode: SubtitlePlaybackMode.Default,
        PreferredSubtitleLanguages: [],
        AlwaysBurnInSubtitleWhenTranscoding: false,
        StartTimeTicks: 0);

    [Fact]
    public void User_defaults_fill_the_tracks_the_client_left_open()
    {
        var source = new MediaSourceInfo { DefaultAudioStreamIndex = 3, DefaultSubtitleStreamIndex = -1 };

        var constraints = LocalMediaPlanner.WithUserDefaults(_declared, source);

        Assert.Equal(3, constraints.PreferredAudioStreamIndex);
        Assert.Equal(-1, constraints.PreferredSubtitleStreamIndex);
    }

    [Fact]
    public void A_user_with_no_default_subtitle_gets_none_whatever_mode_the_client_declared()
    {
        var source = new MediaSourceInfo { DefaultSubtitleStreamIndex = null };

        Assert.Equal(-1, LocalMediaPlanner.WithUserDefaults(_declared, source).PreferredSubtitleStreamIndex);
    }

    [Fact]
    public void An_explicit_client_choice_wins_over_the_user_default()
    {
        var source = new MediaSourceInfo { DefaultAudioStreamIndex = 3, DefaultSubtitleStreamIndex = -1 };

        var constraints = LocalMediaPlanner.WithUserDefaults(
            _declared with { PreferredAudioStreamIndex = 1, PreferredSubtitleStreamIndex = 4 },
            source);

        Assert.Equal(1, constraints.PreferredAudioStreamIndex);
        Assert.Equal(4, constraints.PreferredSubtitleStreamIndex);
    }

    [Fact]
    public void A_later_direct_play_source_uses_its_own_user_defaults()
    {
        var capabilities = new ClientCapabilities(
            new DecodeCapabilities(
                [new DecodeProfile(MediaKind.Video, ["mp4"], ["h264"], ["aac"])],
                [new VideoCodecCapability("h264", [], null, null, [], null, null)],
                [new AudioCodecCapability("aac", null, null, null, null)],
                [new SubtitleCapability("srt", SubtitleDeliveryMethod.External)],
                false,
                false),
            []);
        var first = Source("first", "unsupported", 1, 3);
        var second = Source("second", "h264", 2, 4);

        var plan = Planner().Plan(Video(capabilities, first, second), out _);

        Assert.NotNull(plan);
        Assert.Equal("second", plan.Decision.SelectedSource);
        Assert.Equal(2, plan.Decision.SelectedStreams.Audio);
        Assert.Equal(4, plan.Decision.SelectedStreams.Subtitle?.Index);
    }

    [Fact]
    public void A_film_whose_streams_the_client_decodes_in_another_container_is_remuxed()
    {
        var plan = Planner().Plan(Video(Browser(hlsOutput: true), Source("film", "h264", 1, 2, "mkv")), out var refusal);

        Assert.NotNull(plan);
        Assert.Equal(LocalMediaRefusal.None, refusal);
        Assert.Equal(PlaybackMethod.Remux, plan.Execution.Method);
        Assert.Equal(StreamingProtocol.Hls, plan.Execution.Protocol);
        Assert.Equal("mp4", plan.Execution.Container);
        Assert.Equal(1, plan.Execution.AudioStreamIndex);
        Assert.True(LocalMediaPlanner.IsExecutableRemux(plan.Execution));
        Assert.Equal(TranscodeReason.ContainerNotSupported, plan.TranscodeReasons);
    }

    [Fact]
    public void A_direct_play_version_is_preferred_over_an_earlier_version_that_needs_a_remux()
    {
        var plan = Planner().Plan(Video(Browser(hlsOutput: true), Source("matroska", "h264", 1, 3, "mkv"), Source("mp4", "h264", 2, 4)), out _);

        Assert.Equal(PlaybackMethod.DirectPlay, plan?.Execution.Method);
        Assert.Equal("mp4", plan?.Decision.SelectedSource);
        Assert.Equal(2, plan?.Decision.SelectedStreams.Audio);
        Assert.Equal((TranscodeReason)0, plan?.TranscodeReasons);
    }

    /// <summary>
    /// A reason to refuse one version is no reason to refuse the item: another version of it plays.
    /// </summary>
    [Fact]
    public void A_version_this_server_cannot_convert_does_not_refuse_the_item_when_another_one_plays()
    {
        var plan = Planner(canTonemap: false).Plan(Video(SdrClient(), HdrFilm("hdr"), Source("sdr", "h264", 1, 2)), out var refusal);

        Assert.Equal("sdr", plan?.Execution.SourceId);
        Assert.Equal(PlaybackMethod.DirectPlay, plan?.Execution.Method);
        Assert.Equal(LocalMediaRefusal.None, refusal);
    }

    [Fact]
    public void A_remux_with_no_declared_hls_output_has_no_plan()
    {
        Assert.Null(Planner().Plan(Video(Browser(hlsOutput: false), Source("film", "h264", 1, 2, "mkv")), out var refusal));
        Assert.Equal(LocalMediaRefusal.None, refusal);
    }

    [Theory]
    [InlineData(TransformKind.TranscodeAudio)]
    [InlineData(TransformKind.TranscodeVideo)]
    [InlineData(TransformKind.Downmix)]
    [InlineData(TransformKind.Tonemap)]
    [InlineData(TransformKind.BurnInSubtitle)]
    public void A_plan_that_would_encode_is_not_an_executable_remux(TransformKind encoding)
    {
        var copy = new PlaybackExecutionPlan(
            Method: PlaybackMethod.Remux,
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
            AudioChannels: null,
            TotalBitrate: null,
            SubtitleStreamIndex: null,
            SubtitleDelivery: null,
            SubtitleFormat: null,
            Transforms: [TransformKind.RemuxContainer, TransformKind.CopyVideo, TransformKind.CopyAudio]);

        Assert.True(LocalMediaPlanner.IsExecutableRemux(copy));
        Assert.False(LocalMediaPlanner.IsExecutableRemux(copy with { Transforms = [.. copy.Transforms, encoding] }));
        Assert.False(LocalMediaPlanner.IsExecutableRemux(copy with { Protocol = StreamingProtocol.Http }));
        Assert.False(LocalMediaPlanner.IsExecutableRemux(copy with { Container = "mkv" }));
        Assert.False(LocalMediaPlanner.IsExecutableRemux(copy with { Method = PlaybackMethod.Transcode }));
        Assert.False(LocalMediaPlanner.IsExecutableRemux(copy with { SubtitleStreamIndex = 2, SubtitleDelivery = SubtitleDeliveryMethod.Burn }));
        Assert.False(LocalMediaPlanner.IsExecutableRemux(null));
    }

    [Fact]
    public void An_audio_track_the_client_decodes_is_played_as_it_is()
        => Assert.Equal(PlaybackMethod.DirectPlay, Planner().Plan(Audio(AudioPlayer(["mp3"]), Track("track", "mp3")), out _)?.Execution.Method);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_audio_track_the_client_does_not_decode_is_transcoded_to_aac_over_hls(bool coverArt)
    {
        var track = Track("track", "flac");
        if (coverArt)
        {
            // An embedded picture is a video stream to the prober; it is not what an audio session plays.
            track.MediaStreams = [.. track.MediaStreams, new MediaStream { Index = 1, Type = MediaStreamType.EmbeddedImage, Codec = "mjpeg" }];
        }

        var executed = Planner().Plan(Audio(AudioPlayer(["mp3"]), track), out _)?.Execution;

        Assert.NotNull(executed);
        Assert.Equal(PlaybackMethod.Transcode, executed.Method);
        Assert.Null(executed.VideoStreamIndex);
        Assert.Equal(0, executed.AudioStreamIndex);
        Assert.Equal("aac", executed.AudioCodec);
        Assert.True(LocalMediaPlanner.IsExecutableAudioTranscode(executed));
        Assert.True(LocalMediaPlanner.IsExecutableHlsOutput(executed));
    }

    [Fact]
    public void An_audio_transcode_to_a_target_other_than_aac_is_refused()
    {
        var mp3Output = AudioPlayer(["mp3"]) with
        {
            OutputProfiles = [new PlaybackOutputProfile(MediaKind.Audio, StreamingProtocol.Hls, "ts", [], ["mp3"], null, null, null)],
        };

        Assert.Null(Planner().Plan(Audio(mp3Output, Track("track", "flac")), out _));
    }

    [Fact]
    public void A_video_transcode_is_re_planned_to_h264_when_the_client_decodes_it_and_refused_when_it_does_not()
    {
        var film = Source("film", "mpeg4", 1, 2, "avi");
        var hevcOutput = Browser(hlsOutput: true) with
        {
            OutputProfiles = [new PlaybackOutputProfile(MediaKind.Video, StreamingProtocol.Hls, "mp4", ["hevc"], ["aac"], null, null, null)],
        };

        // Decodes H.264: encoded to it.
        var plan = Planner().Plan(Video(hevcOutput, film), out _);
        Assert.Equal(PlaybackMethod.Transcode, plan?.Execution.Method);
        Assert.Equal("h264", plan?.Execution.VideoCodec);

        // Decodes HEVC only: the only transcode is to HEVC, which is refused.
        var hevcOnly = hevcOutput with
        {
            Decode = hevcOutput.Decode with
            {
                DirectPlayProfiles = [new DecodeProfile(MediaKind.Video, ["mp4"], ["hevc"], ["aac"])],
                VideoCodecs = [new VideoCodecCapability("hevc", [], null, null, [], null, null)],
            },
        };
        Assert.Null(Planner().Plan(Video(hevcOnly, film), out var refusal));
        Assert.Equal(LocalMediaRefusal.TranscodeTargetNotExecuted, refusal);
    }

    [Fact]
    public void A_remux_of_a_codec_the_session_does_not_encode_stays_allowed()
    {
        var hevcFilm = Source("film", "hevc", 1, 2, "mkv");
        var hevcClient = Browser(hlsOutput: true) with
        {
            Decode = Browser(hlsOutput: true).Decode with
            {
                DirectPlayProfiles = [new DecodeProfile(MediaKind.Video, ["mp4"], ["hevc"], ["aac"])],
                VideoCodecs = [new VideoCodecCapability("hevc", [], null, null, [], null, null)],
            },
            OutputProfiles = [new PlaybackOutputProfile(MediaKind.Video, StreamingProtocol.Hls, "mp4", ["hevc"], ["aac"], null, null, null)],
        };

        Assert.Equal(PlaybackMethod.Remux, Planner().Plan(Video(hevcClient, hevcFilm), out _)?.Execution.Method);
    }

    [Fact]
    public void An_audio_track_whose_codec_the_client_decodes_in_another_container_is_remuxed()
    {
        var track = Track("track", "aac");
        track.Container = "mka";
        track.Path = "track.mka";

        var executed = Planner().Plan(Audio(AudioPlayer(["mp3", "aac"]), track), out _)?.Execution;

        Assert.NotNull(executed);
        Assert.Equal(PlaybackMethod.Remux, executed.Method);
        Assert.Null(executed.VideoStreamIndex);
        Assert.Equal(0, executed.AudioStreamIndex);
        Assert.Contains(TransformKind.CopyAudio, executed.Transforms);
        Assert.True(LocalMediaPlanner.IsExecutableAudioRemux(executed));
        Assert.True(LocalMediaPlanner.IsExecutableHlsOutput(executed));
    }

    [Fact]
    public void An_opened_tuner_stream_is_remuxed_into_hls_never_played_as_it_is()
    {
        var tuner = Source("tuner", "h264", 1, -1, container: "ts");
        tuner.Path = "http://127.0.0.1/LiveTv/LiveStreamFiles/live-1/stream.ts";
        tuner.Protocol = MediaProtocol.Http;
        tuner.IsInfiniteStream = true;
        tuner.LiveStreamId = "live-1";
        tuner.MediaStreams = [.. tuner.MediaStreams.Where(stream => stream.Type != MediaStreamType.Subtitle)];
        var browser = Browser(hlsOutput: true) with
        {
            Decode = Browser(hlsOutput: true).Decode with { DirectPlayProfiles = [new DecodeProfile(MediaKind.Video, ["ts", "mp4"], ["h264"], ["aac"])] },
        };

        var executed = Planner().Plan(Video(browser, tuner) with { LiveStreamId = "live-1" }, out _)?.Execution;

        // The client could play the container as it is; an infinite, server-only stream still is not handed over.
        Assert.Equal(PlaybackMethod.Remux, executed?.Method);
        Assert.True(LocalMediaPlanner.IsExecutableHlsOutput(executed));
    }

    [Fact]
    public void A_tuner_stream_the_session_did_not_open_is_refused()
    {
        var tuner = Source("tuner", "h264", 1, -1, container: "ts");
        tuner.Protocol = MediaProtocol.Http;
        tuner.IsInfiniteStream = true;
        tuner.LiveStreamId = "someone-else";

        Assert.Null(Planner().Plan(Video(Browser(hlsOutput: true), tuner) with { LiveStreamId = "live-1" }, out var refusal));
        Assert.Equal(LocalMediaRefusal.NotTheHeldLiveStream, refusal);
    }

    [Fact]
    public void An_item_without_the_named_source_or_without_any_is_refused()
    {
        var film = Video(Browser(hlsOutput: true), Source("film", "h264", 1, 2));

        Assert.Null(Planner().Plan(film with { MediaSourceId = "withdrawn" }, out var refusal));
        Assert.Equal(LocalMediaRefusal.NoSource, refusal);
        Assert.Null(Planner().Plan(film with { MediaSources = [] }, out refusal));
        Assert.Equal(LocalMediaRefusal.NoSource, refusal);
        Assert.NotNull(Planner().Plan(film with { MediaSourceId = "film" }, out _));
    }

    [Theory]
    [InlineData("PGSSUB", false)]
    [InlineData("ass", false)]
    [InlineData("subrip", true)]
    public void A_subtitle_the_client_cannot_render_is_burnt_in(string codec, bool external)
    {
        var film = Source("film", "h264", 1, 2, "mkv");
        film.MediaStreams = [.. film.MediaStreams.Where(stream => stream.Type != MediaStreamType.Subtitle),
            new MediaStream { Index = 2, Type = MediaStreamType.Subtitle, Codec = codec, IsExternal = external, Path = external ? "film.srt" : null }];
        var noSubtitles = Browser(hlsOutput: true) with
        {
            Decode = Browser(hlsOutput: true).Decode with { SubtitleDelivery = [] },
        };

        var executed = Planner().Plan(Video(noSubtitles, film) with { Constraints = _declared with { PreferredSubtitleStreamIndex = 2 } }, out _)?.Execution;

        Assert.NotNull(executed);
        Assert.Equal(PlaybackMethod.Transcode, executed.Method);
        Assert.Equal(SubtitleDeliveryMethod.Burn, executed.SubtitleDelivery);
        Assert.Equal(2, executed.SubtitleStreamIndex);
        Assert.Contains(TransformKind.BurnInSubtitle, executed.Transforms);
        Assert.Contains(TransformKind.TranscodeVideo, executed.Transforms);
        Assert.True(LocalMediaPlanner.IsExecutableTranscode(executed));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_hdr_source_for_an_sdr_client_is_tone_mapped_where_the_executor_can_and_refused_where_it_cannot(bool canTonemap)
    {
        var executed = Planner(canTonemap).Plan(Video(SdrClient(), HdrFilm("film")), out var refusal)?.Execution;

        if (canTonemap)
        {
            Assert.NotNull(executed);
            Assert.Equal(PlaybackMethod.Transcode, executed.Method);
            Assert.True(LocalMediaPlanner.IsToneMappingToSdr(executed));
            Assert.Equal("h264", executed.VideoCodec);
            Assert.True(LocalMediaPlanner.IsExecutableTranscode(executed));
        }
        else
        {
            Assert.Null(executed);
            Assert.Equal(LocalMediaRefusal.ToneMappingUnavailable, refusal);
        }
    }

    [Theory]
    [InlineData(new[] { "SDR", "HDR10" }, true, LocalMediaRefusal.None)]
    [InlineData(new[] { "SDR", "HDR10" }, false, LocalMediaRefusal.ToneMappingUnavailable)]
    [InlineData(new[] { "HDR10" }, true, LocalMediaRefusal.HdrOutputNotExecuted)]
    public void An_hdr_output_the_session_does_not_execute_becomes_sdr_when_the_client_accepts_it_and_is_refused_otherwise(
        string[] h264Ranges,
        bool canTonemap,
        LocalMediaRefusal expected)
    {
        // HEVC is decoded in SDR only, so the HDR10 source is encoded; H.264, the target, declares HDR10.
        var executed = Planner(canTonemap).Plan(Video(SdrClient(h264Ranges), HdrFilm("film")), out var refusal)?.Execution;

        Assert.Equal(expected, refusal);
        if (expected == LocalMediaRefusal.None)
        {
            Assert.NotNull(executed);
            Assert.True(LocalMediaPlanner.IsToneMappingToSdr(executed));
            Assert.True(LocalMediaPlanner.IsExecutableTranscode(executed));
            Assert.False(LocalMediaPlanner.IsHdrOutputNotExecuted(executed));
        }
        else
        {
            Assert.Null(executed);
        }
    }

    [Fact]
    public void A_subtitle_planned_as_an_hls_rendition_is_delivered_as_the_external_track_the_client_renders()
    {
        var film = Source("film", "h264", 1, 2, "mkv");
        var client = Browser(hlsOutput: true) with
        {
            Decode = Browser(hlsOutput: true).Decode with
            {
                SubtitleDelivery = [new SubtitleCapability("srt", SubtitleDeliveryMethod.Hls), new SubtitleCapability("vtt", SubtitleDeliveryMethod.External)],
            },
        };

        var executed = Planner().Plan(Video(client, film) with { Constraints = _declared with { PreferredSubtitleStreamIndex = 2 } }, out var refusal)?.Execution;

        Assert.NotNull(executed);
        Assert.Equal(SubtitleDeliveryMethod.External, executed.SubtitleDelivery);
        Assert.Equal(2, executed.SubtitleStreamIndex);
        Assert.True(LocalMediaPlanner.IsExecutableHlsOutput(executed));
        Assert.Equal(LocalMediaRefusal.None, refusal);
    }

    [Theory]
    [InlineData(true, LocalMediaRefusal.None)]
    [InlineData(false, LocalMediaRefusal.SubtitleDeliveryNotExecuted)]
    public void A_subtitle_the_client_wants_embedded_is_burnt_in_where_possible_and_refused_otherwise(bool allowTranscoding, LocalMediaRefusal expected)
    {
        var film = Source("film", "h264", 1, 2, "mkv");
        var client = Browser(hlsOutput: true) with
        {
            Decode = Browser(hlsOutput: true).Decode with { SubtitleDelivery = [new SubtitleCapability("srt", SubtitleDeliveryMethod.Embed)] },
        };
        var constraints = _declared with { PreferredSubtitleStreamIndex = 2, AllowTranscoding = allowTranscoding };

        var executed = Planner().Plan(Video(client, film) with { Constraints = constraints }, out var refusal)?.Execution;

        Assert.Equal(expected, refusal);
        if (expected == LocalMediaRefusal.None)
        {
            Assert.NotNull(executed);
            Assert.Equal(SubtitleDeliveryMethod.Burn, executed.SubtitleDelivery);
            Assert.True(LocalMediaPlanner.IsExecutableTranscode(executed));
        }
        else
        {
            Assert.Null(executed);
        }
    }

    [Fact]
    public void An_embedded_subtitle_the_client_reads_in_a_direct_play_stays_embedded()
    {
        var film = Source("film", "h264", 1, 2, "mp4");
        film.MediaStreams = [.. film.MediaStreams.Where(stream => stream.Type != MediaStreamType.Subtitle),
            new MediaStream { Index = 2, Type = MediaStreamType.Subtitle, Codec = "srt", IsExternal = false }];
        var client = Browser(hlsOutput: true) with
        {
            Decode = Browser(hlsOutput: true).Decode with { SubtitleDelivery = [new SubtitleCapability("srt", SubtitleDeliveryMethod.Embed)] },
        };

        var executed = Planner().Plan(Video(client, film) with { Constraints = _declared with { PreferredSubtitleStreamIndex = 2 } }, out _)?.Execution;

        Assert.Equal(PlaybackMethod.DirectPlay, executed?.Method);
        Assert.Equal(SubtitleDeliveryMethod.Embed, executed?.SubtitleDelivery);
    }

    [Fact]
    public void Only_a_tone_mapping_to_sdr_of_an_encoded_video_is_executable()
    {
        var tonemap = new PlaybackExecutionPlan(
            PlaybackMethod.Transcode,
            SourceId: "film",
            Container: "mp4",
            Protocol: StreamingProtocol.Hls,
            VideoStreamIndex: 0,
            VideoCodec: "h264",
            VideoBitrate: null,
            Resolution: null,
            VideoRange: "SDR",
            AudioStreamIndex: 1,
            AudioCodec: "aac",
            AudioBitrate: null,
            AudioChannels: null,
            SubtitleStreamIndex: null,
            SubtitleFormat: null,
            SubtitleDelivery: null,
            TotalBitrate: null,
            Transforms: [TransformKind.RemuxContainer, TransformKind.TranscodeVideo, TransformKind.Tonemap, TransformKind.CopyAudio]);

        Assert.True(LocalMediaPlanner.IsExecutableTranscode(tonemap));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(tonemap with { VideoRange = "HDR10" }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(tonemap with { VideoRange = null }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(tonemap with { Transforms = [TransformKind.RemuxContainer, TransformKind.TranscodeVideo, TransformKind.CopyAudio] }));
        Assert.True(LocalMediaPlanner.IsExecutableTranscode(tonemap with { VideoRange = null, Transforms = [TransformKind.RemuxContainer, TransformKind.TranscodeVideo, TransformKind.CopyAudio] }));
    }

    [Fact]
    public void A_burn_in_is_executable_only_with_the_video_encoded_to_h264()
    {
        var burn = new PlaybackExecutionPlan(
            PlaybackMethod.Transcode,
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
            AudioChannels: null,
            SubtitleStreamIndex: 2,
            SubtitleFormat: "PGSSUB",
            SubtitleDelivery: SubtitleDeliveryMethod.Burn,
            TotalBitrate: null,
            Transforms: [TransformKind.RemuxContainer, TransformKind.TranscodeVideo, TransformKind.CopyAudio, TransformKind.BurnInSubtitle]);

        Assert.True(LocalMediaPlanner.IsExecutableTranscode(burn));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(burn with { SubtitleStreamIndex = null }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(burn with { Transforms = [TransformKind.RemuxContainer, TransformKind.CopyVideo, TransformKind.CopyAudio, TransformKind.BurnInSubtitle] }));
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(burn with { Transforms = [TransformKind.RemuxContainer, TransformKind.TranscodeVideo, TransformKind.CopyAudio] }));
        Assert.False(LocalMediaPlanner.IsExecutableRemux(burn with { Method = PlaybackMethod.Remux }));
    }

    [Theory]
    [InlineData("mpeg4", "avi", PlaybackMethod.Transcode)]
    [InlineData("h264", "mkv", PlaybackMethod.Remux)]
    public void A_client_with_no_hls_output_is_served_a_progressive_one(string videoCodec, string container, PlaybackMethod expected)
    {
        var progressiveOnly = Browser(hlsOutput: false) with
        {
            Decode = Browser(hlsOutput: false).Decode with { SupportsHls = false },
            OutputProfiles = [new PlaybackOutputProfile(MediaKind.Video, StreamingProtocol.Http, "ts", ["h264"], ["aac"], null, null, null)],
        };

        var executed = Planner().Plan(Video(progressiveOnly, Source("film", videoCodec, 1, 2, container)), out _)?.Execution;

        Assert.NotNull(executed);
        Assert.Equal(expected, executed.Method);
        Assert.Equal(StreamingProtocol.Http, executed.Protocol);
        Assert.Equal("ts", executed.Container);
        Assert.True(LocalMediaPlanner.IsExecutableProgressive(executed));
        Assert.False(LocalMediaPlanner.IsExecutableHlsOutput(executed));
    }

    [Fact]
    public void A_progressive_output_follows_the_hls_rules_in_its_own_containers()
    {
        var plan = new PlaybackExecutionPlan(
            PlaybackMethod.Transcode,
            SourceId: "film",
            Container: "ts",
            Protocol: StreamingProtocol.Http,
            VideoStreamIndex: 0,
            VideoCodec: "h264",
            VideoBitrate: null,
            Resolution: null,
            VideoRange: null,
            AudioStreamIndex: 1,
            AudioCodec: "aac",
            AudioBitrate: null,
            AudioChannels: null,
            SubtitleStreamIndex: null,
            SubtitleFormat: null,
            SubtitleDelivery: null,
            TotalBitrate: null,
            Transforms: [TransformKind.RemuxContainer, TransformKind.TranscodeVideo, TransformKind.CopyAudio]);

        Assert.True(LocalMediaPlanner.IsExecutableProgressive(plan));
        Assert.True(LocalMediaPlanner.IsExecutableProgressive(plan with { Container = "mkv" }));
        Assert.False(LocalMediaPlanner.IsExecutableProgressive(plan with { Container = "mp4" }));
        Assert.False(LocalMediaPlanner.IsExecutableProgressive(plan with { Protocol = StreamingProtocol.Hls }));
        Assert.False(LocalMediaPlanner.IsExecutableProgressive(plan with { VideoCodec = "hevc" }));
        Assert.True(LocalMediaPlanner.IsExecutableProgressive(plan with
        {
            Container = "aac",
            VideoStreamIndex = null,
            VideoCodec = null,
            Transforms = [TransformKind.RemuxContainer, TransformKind.TranscodeAudio],
        }));
        Assert.False(LocalMediaPlanner.IsExecutableProgressive(plan with { Method = PlaybackMethod.DirectPlay }));
    }

    [Fact]
    public void A_seekable_remote_file_is_executed_by_the_session_never_played_as_it_is()
    {
        var remote = Source("film", "h264", 1, -1, "mp4");
        remote.Path = "http://media.example/film.mp4";
        remote.Protocol = MediaProtocol.Http;
        remote.IsRemote = true;
        remote.RunTimeTicks = TimeSpan.FromMinutes(90).Ticks;
        remote.MediaStreams = [.. remote.MediaStreams.Where(stream => stream.Type != MediaStreamType.Subtitle)];

        var executed = Planner().Plan(Video(Browser(hlsOutput: true), remote), out _)?.Execution;

        // The browser plays H.264/AAC in MP4 as it is; a remote url is still not handed to it.
        Assert.NotNull(executed);
        Assert.NotEqual(PlaybackMethod.DirectPlay, executed.Method);
        Assert.True(LocalMediaPlanner.IsExecutableSessionOutput(executed));
        Assert.True(LocalMediaPlanner.IsSeekableRemoteSource(remote));
    }

    [Theory]
    [InlineData("http://media.example/live", MediaProtocol.Http, 0L)]
    [InlineData("rtsp://camera.example/stream", MediaProtocol.Rtsp, 600_000_000L)]
    public void A_non_local_source_no_session_provider_reads_is_refused(string path, MediaProtocol protocol, long runTimeTicks)
    {
        var remote = Source("film", "h264", 1, -1, "ts");
        remote.Path = path;
        remote.Protocol = protocol;
        remote.IsRemote = true;
        remote.RunTimeTicks = runTimeTicks == 0 ? null : runTimeTicks;

        Assert.Null(Planner().Plan(Video(Browser(hlsOutput: true), remote), out var refusal));
        Assert.Equal(LocalMediaRefusal.NoSessionProvider, refusal);
        Assert.False(LocalMediaPlanner.IsSeekableRemoteSource(remote));
    }

    [Theory]
    [InlineData(VideoType.Dvd)]
    [InlineData(VideoType.BluRay)]
    public void A_disc_folder_is_executed_by_the_session_never_played_as_it_is(VideoType videoType)
    {
        var disc = Source("disc", "h264", 1, -1, "mp4");
        disc.Path = "/media/Disc Probe";
        disc.VideoType = videoType;
        disc.MediaStreams = [.. disc.MediaStreams.Where(stream => stream.Type != MediaStreamType.Subtitle)];

        var executed = Planner().Plan(Video(Browser(hlsOutput: true), disc), out _)?.Execution;

        Assert.NotEqual(PlaybackMethod.DirectPlay, executed?.Method);
        Assert.True(LocalMediaPlanner.IsExecutableSessionOutput(executed));
        Assert.True(LocalMediaPlanner.IsLocalDiscSource(disc));
    }

    [Theory]
    [InlineData(IsoType.Dvd)]
    [InlineData(IsoType.BluRay)]
    public void A_disc_image_this_ffmpeg_opens_is_executed_by_the_session_never_played_as_it_is(IsoType isoType)
    {
        var image = DiscImage(isoType);

        var executed = Planner(canReadDiscImage: kind => kind == isoType).Plan(Video(Browser(hlsOutput: true), image), out _)?.Execution;

        Assert.NotEqual(PlaybackMethod.DirectPlay, executed?.Method);
        Assert.True(LocalMediaPlanner.IsExecutableSessionOutput(executed));
        Assert.True(LocalMediaPlanner.IsLocalDiscImageSource(image));
        Assert.False(LocalMediaPlanner.IsLocalFileSource(image));
    }

    [Theory]
    [InlineData(IsoType.Dvd)]
    [InlineData(IsoType.BluRay)]
    [InlineData(null)]
    public void A_disc_image_this_ffmpeg_cannot_open_is_refused(IsoType? isoType)
    {
        // The other kind opens; this one does not, or the scan never recognised it.
        var planner = Planner(canReadDiscImage: kind => kind != isoType && isoType is not null);

        Assert.Null(planner.Plan(Video(Browser(hlsOutput: true), DiscImage(isoType)), out var refusal));
        Assert.Equal(LocalMediaRefusal.NoSessionProvider, refusal);
    }

    [Fact]
    public void Only_an_hls_copy_of_one_audio_stream_is_an_executable_audio_remux()
    {
        var remux = new PlaybackExecutionPlan(
            PlaybackMethod.Remux,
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
            AudioChannels: null,
            SubtitleStreamIndex: null,
            SubtitleFormat: null,
            SubtitleDelivery: null,
            TotalBitrate: null,
            Transforms: [TransformKind.RemuxContainer, TransformKind.CopyAudio]);

        Assert.True(LocalMediaPlanner.IsExecutableAudioRemux(remux));
        Assert.True(LocalMediaPlanner.IsExecutableAudioRemux(remux with { Container = "ts" }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioRemux(remux with { Container = "mka" }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioRemux(remux with { AudioCodec = null }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioRemux(remux with { Protocol = StreamingProtocol.Http }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioRemux(remux with { Method = PlaybackMethod.Transcode }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioRemux(remux with { Transforms = [TransformKind.RemuxContainer, TransformKind.TranscodeAudio] }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioRemux(remux with { Transforms = [TransformKind.RemuxContainer, TransformKind.CopyAudio, TransformKind.Downmix] }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioRemux(remux with { AudioStreamIndex = null }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioRemux(remux with { VideoStreamIndex = 1, VideoCodec = "h264", Transforms = [TransformKind.RemuxContainer, TransformKind.CopyVideo, TransformKind.CopyAudio] }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioRemux(null));

        // An audio remux is neither a video remux nor an audio transcode.
        Assert.False(LocalMediaPlanner.IsExecutableRemux(remux));
        Assert.False(LocalMediaPlanner.IsExecutableAudioTranscode(remux));
    }

    [Fact]
    public void Only_an_hls_aac_transcode_of_one_audio_stream_is_an_executable_audio_transcode()
    {
        var audio = new PlaybackExecutionPlan(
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
            SubtitleStreamIndex: null,
            SubtitleFormat: null,
            SubtitleDelivery: null,
            TotalBitrate: null,
            Transforms: [TransformKind.RemuxContainer, TransformKind.TranscodeAudio, TransformKind.Downmix]);

        Assert.True(LocalMediaPlanner.IsExecutableAudioTranscode(audio));
        Assert.True(LocalMediaPlanner.IsExecutableAudioTranscode(audio with { Container = "ts" }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioTranscode(audio with { Container = "mp3" }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioTranscode(audio with { AudioCodec = "mp3" }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioTranscode(audio with { Protocol = StreamingProtocol.Http }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioTranscode(audio with { Method = PlaybackMethod.Remux, Transforms = [TransformKind.RemuxContainer, TransformKind.CopyAudio] }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioTranscode(audio with { Transforms = [TransformKind.RemuxContainer, TransformKind.CopyAudio] }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioTranscode(audio with { AudioStreamIndex = null }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioTranscode(audio with { VideoStreamIndex = 1, VideoCodec = "h264" }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioTranscode(audio with { SubtitleStreamIndex = 2, SubtitleFormat = "srt", SubtitleDelivery = SubtitleDeliveryMethod.External }));
        Assert.False(LocalMediaPlanner.IsExecutableAudioTranscode(null));

        // A video plan is never an audio one, and the reverse.
        Assert.False(LocalMediaPlanner.IsExecutableTranscode(audio));
        Assert.False(LocalMediaPlanner.IsExecutableRemux(audio));
    }

    private static LocalMediaPlanner Planner(bool canTonemap = false, Func<IsoType, bool>? canReadDiscImage = null)
        => new(new PlaybackEngine(), NullLogger<LocalMediaPlanner>.Instance, () => canTonemap, canReadDiscImage ?? (static _ => false));

    private static PlaybackSessionRequest Video(ClientCapabilities capabilities, params MediaSourceInfo[] sources)
        => new(MediaKind.Video, Guid.NewGuid(), Guid.NewGuid(), null, sources, null, capabilities, _declared);

    private static PlaybackSessionRequest Audio(ClientCapabilities capabilities, MediaSourceInfo track)
        => Video(capabilities, track) with { Kind = MediaKind.Audio };

    private static MediaSourceInfo DiscImage(IsoType? isoType)
    {
        var image = Source("image", "h264", 1, -1, "iso");
        image.Path = "/media/Disc Probe.iso";
        image.VideoType = VideoType.Iso;
        image.IsoType = isoType;
        image.MediaStreams = [.. image.MediaStreams.Where(stream => stream.Type != MediaStreamType.Subtitle)];
        return image;
    }

    private static ClientCapabilities Browser(bool hlsOutput)
        => new(
            new DecodeCapabilities(
                [new DecodeProfile(MediaKind.Video, ["mp4"], ["h264"], ["aac"])],
                [new VideoCodecCapability("h264", [], null, null, [], null, null)],
                [new AudioCodecCapability("aac", null, null, null, null)],
                [new SubtitleCapability("srt", SubtitleDeliveryMethod.External)],
                true,
                false),
            hlsOutput ? [new PlaybackOutputProfile(MediaKind.Video, StreamingProtocol.Hls, "mp4", ["h264"], ["aac"], null, null, null)] : []);

    /// <summary>
    /// A browser that decodes HEVC in SDR only, and H.264 in the given ranges.
    /// </summary>
    private static ClientCapabilities SdrClient(params string[] h264Ranges)
    {
        var browser = Browser(hlsOutput: true);
        return browser with
        {
            Decode = browser.Decode with
            {
                DirectPlayProfiles = [new DecodeProfile(MediaKind.Video, ["mp4"], ["h264", "hevc"], ["aac"])],
                VideoCodecs =
                [
                    new VideoCodecCapability("h264", [], null, null, h264Ranges is [] ? ["SDR"] : h264Ranges, null, null),
                    new VideoCodecCapability("hevc", [], null, null, ["SDR"], null, null),
                ],
            },
        };
    }

    private static MediaSourceInfo HdrFilm(string id)
    {
        var film = Source(id, "hevc", 1, 2, "mkv");
        film.MediaStreams = [new MediaStream { Index = 0, Type = MediaStreamType.Video, Codec = "hevc", BitDepth = 10, ColorTransfer = "smpte2084", ColorPrimaries = "bt2020", ColorSpace = "bt2020nc" },
            .. film.MediaStreams.Where(stream => stream.Type != MediaStreamType.Video)];
        return film;
    }

    private static MediaSourceInfo Source(string id, string videoCodec, int audioIndex, int subtitleIndex, string container = "mp4")
        => new()
        {
            Id = id,
            Path = id + "." + container,
            Protocol = MediaProtocol.File,
            VideoType = VideoType.VideoFile,
            Container = container,
            SupportsDirectStream = true,
            SupportsTranscoding = true,
            SupportsDirectPlay = true,
            DefaultAudioStreamIndex = audioIndex,
            DefaultSubtitleStreamIndex = subtitleIndex,
            MediaStreams =
            [
                new MediaStream { Index = 0, Type = MediaStreamType.Video, Codec = videoCodec },
                new MediaStream { Index = audioIndex, Type = MediaStreamType.Audio, Codec = "aac", IsDefault = true },
                new MediaStream { Index = subtitleIndex, Type = MediaStreamType.Subtitle, Codec = "srt", IsExternal = true },
            ],
        };

    private static ClientCapabilities AudioPlayer(string[] codecs)
        => new(
            new DecodeCapabilities(
                [new DecodeProfile(MediaKind.Audio, codecs, [], codecs)],
                [],
                [.. codecs.Select(codec => new AudioCodecCapability(codec, null, null, null, null))],
                [],
                true,
                false),
            [new PlaybackOutputProfile(MediaKind.Audio, StreamingProtocol.Hls, "mp4", [], ["aac"], null, null, null)]);

    private static MediaSourceInfo Track(string id, string codec)
        => new()
        {
            Id = id,
            Path = id + "." + codec,
            Protocol = MediaProtocol.File,
            Container = codec,
            SupportsDirectStream = true,
            SupportsTranscoding = true,
            SupportsDirectPlay = true,
            DefaultAudioStreamIndex = 0,
            MediaStreams = [new MediaStream { Index = 0, Type = MediaStreamType.Audio, Codec = codec, IsDefault = true }],
        };
}
