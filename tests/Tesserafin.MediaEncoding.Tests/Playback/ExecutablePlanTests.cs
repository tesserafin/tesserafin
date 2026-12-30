using Tesserafin.MediaEncoding.Playback;
using Tesserafin.Playback.Decision;
using Xunit;

namespace Tesserafin.MediaEncoding.Tests.Playback;

/// <summary>
/// Which plans the session routes execute: every plan here differs from an executable one in a single way.
/// </summary>
public sealed class ExecutablePlanTests
{
    private static readonly PlaybackExecutionPlan _filmRemux = new(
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

    private static readonly PlaybackExecutionPlan _videoTranscode = _filmRemux with
    {
        Method = PlaybackMethod.Transcode,
        Transforms = [TransformKind.RemuxContainer, TransformKind.TranscodeVideo, TransformKind.CopyAudio],
    };

    private static readonly PlaybackExecutionPlan _audioTranscode = _videoTranscode with
    {
        AudioChannels = 2,
        Transforms = [TransformKind.RemuxContainer, TransformKind.CopyVideo, TransformKind.TranscodeAudio],
    };

    private static readonly PlaybackExecutionPlan _trackRemux = _filmRemux with
    {
        SourceId = "track",
        VideoStreamIndex = null,
        VideoCodec = null,
        AudioStreamIndex = 0,
        Transforms = [TransformKind.RemuxContainer, TransformKind.CopyAudio],
    };

    private static readonly PlaybackExecutionPlan _trackTranscode = _trackRemux with
    {
        Method = PlaybackMethod.Transcode,
        AudioChannels = 2,
        Transforms = [TransformKind.RemuxContainer, TransformKind.TranscodeAudio, TransformKind.Downmix],
    };

    [Theory]
    [InlineData(TransformKind.TranscodeAudio)]
    [InlineData(TransformKind.TranscodeVideo)]
    [InlineData(TransformKind.Downmix)]
    [InlineData(TransformKind.Tonemap)]
    [InlineData(TransformKind.BurnInSubtitle)]
    public void A_remux_encodes_nothing(TransformKind encoding)
    {
        Assert.False(ExecutablePlan.IsRemux(_filmRemux with { Transforms = [.. _filmRemux.Transforms, encoding] }));
    }

    [Fact]
    public void A_remux_copies_a_film_into_hls_segments()
    {
        Assert.True(ExecutablePlan.IsRemux(_filmRemux));
        Assert.True(ExecutablePlan.IsRemux(_filmRemux with { Container = "ts" }));
        Assert.False(ExecutablePlan.IsRemux(_filmRemux with { Container = "mkv" }));
        Assert.False(ExecutablePlan.IsRemux(_filmRemux with { Protocol = StreamingProtocol.Http }));
        Assert.False(ExecutablePlan.IsRemux(_filmRemux with { Method = PlaybackMethod.Transcode }));
        Assert.False(ExecutablePlan.IsRemux(_filmRemux with { VideoCodec = null }));
        Assert.False(ExecutablePlan.IsRemux(_filmRemux with { AudioCodec = null }));
        Assert.False(ExecutablePlan.IsRemux(_filmRemux with { SubtitleStreamIndex = 2, SubtitleDelivery = SubtitleDeliveryMethod.Burn }));
        Assert.False(ExecutablePlan.IsRemux(null));
    }

    [Fact]
    public void An_audio_remux_copies_one_audio_stream_into_hls_segments()
    {
        Assert.True(ExecutablePlan.IsAudioRemux(_trackRemux));
        Assert.True(ExecutablePlan.IsAudioRemux(_trackRemux with { Container = "ts" }));
        Assert.False(ExecutablePlan.IsAudioRemux(_trackRemux with { Container = "mka" }));
        Assert.False(ExecutablePlan.IsAudioRemux(_trackRemux with { AudioCodec = null }));
        Assert.False(ExecutablePlan.IsAudioRemux(_trackRemux with { Protocol = StreamingProtocol.Http }));
        Assert.False(ExecutablePlan.IsAudioRemux(_trackRemux with { Method = PlaybackMethod.Transcode }));
        Assert.False(ExecutablePlan.IsAudioRemux(_trackRemux with { Transforms = [TransformKind.RemuxContainer, TransformKind.TranscodeAudio] }));
        Assert.False(ExecutablePlan.IsAudioRemux(_trackRemux with { Transforms = [.. _trackRemux.Transforms, TransformKind.Downmix] }));
        Assert.False(ExecutablePlan.IsAudioRemux(_trackRemux with { AudioStreamIndex = null }));
        Assert.False(ExecutablePlan.IsAudioRemux(_filmRemux));
        Assert.False(ExecutablePlan.IsAudioRemux(null));
    }

    [Fact]
    public void A_transcode_encodes_the_video_the_audio_or_both_to_the_codecs_it_writes()
    {
        Assert.True(ExecutablePlan.IsTranscode(_audioTranscode));
        Assert.True(ExecutablePlan.IsTranscode(_audioTranscode with { AudioCodec = "ac3" }));
        Assert.True(ExecutablePlan.IsTranscode(_audioTranscode with { AudioCodec = "eac3" }));
        Assert.True(ExecutablePlan.IsTranscode(_videoTranscode));
        Assert.True(ExecutablePlan.IsTranscode(_videoTranscode with { Container = "ts" }));
        Assert.True(ExecutablePlan.IsTranscode(_videoTranscode with { Transforms = [TransformKind.TranscodeVideo, TransformKind.TranscodeAudio, TransformKind.Downmix] }));
        Assert.True(ExecutablePlan.IsTranscode(_videoTranscode with { VideoCodec = "hevc" }));
        Assert.True(ExecutablePlan.IsTranscode(_videoTranscode with { VideoCodec = "av1" }));
        Assert.False(ExecutablePlan.IsTranscode(_videoTranscode with { VideoCodec = "hevc", Container = "ts" }));
        Assert.False(ExecutablePlan.IsTranscode(_videoTranscode with { VideoCodec = "vp9" }));
        Assert.False(ExecutablePlan.IsTranscode(_audioTranscode with { AudioCodec = "mp3" }));
        Assert.False(ExecutablePlan.IsTranscode(_audioTranscode with { Container = "mkv" }));
        Assert.False(ExecutablePlan.IsTranscode(_audioTranscode with { Protocol = StreamingProtocol.Http }));
        Assert.False(ExecutablePlan.IsTranscode(_audioTranscode with { Method = PlaybackMethod.Remux }));
        Assert.False(ExecutablePlan.IsTranscode(_audioTranscode with { Transforms = _filmRemux.Transforms }));
        Assert.False(ExecutablePlan.IsTranscode(_audioTranscode with { VideoStreamIndex = null }));
        Assert.False(ExecutablePlan.IsTranscode(null));
    }

    [Fact]
    public void An_audio_transcode_encodes_one_audio_stream_to_aac()
    {
        Assert.True(ExecutablePlan.IsAudioTranscode(_trackTranscode));
        Assert.True(ExecutablePlan.IsAudioTranscode(_trackTranscode with { Container = "ts" }));
        Assert.False(ExecutablePlan.IsAudioTranscode(_trackTranscode with { Container = "mp3" }));
        Assert.False(ExecutablePlan.IsAudioTranscode(_trackTranscode with { AudioCodec = "mp3" }));
        Assert.False(ExecutablePlan.IsAudioTranscode(_trackTranscode with { Protocol = StreamingProtocol.Http }));
        Assert.False(ExecutablePlan.IsAudioTranscode(_trackTranscode with { Transforms = _trackRemux.Transforms }));
        Assert.False(ExecutablePlan.IsAudioTranscode(_trackTranscode with { AudioStreamIndex = null }));
        Assert.False(ExecutablePlan.IsAudioTranscode(_trackTranscode with { VideoStreamIndex = 1, VideoCodec = "h264" }));
        Assert.False(ExecutablePlan.IsAudioTranscode(_trackTranscode with { SubtitleStreamIndex = 2, SubtitleFormat = "srt", SubtitleDelivery = SubtitleDeliveryMethod.External }));
        Assert.False(ExecutablePlan.IsAudioTranscode(_trackRemux));
        Assert.False(ExecutablePlan.IsAudioTranscode(null));
    }

    [Fact]
    public void The_only_tone_mapping_is_to_sdr_of_the_video_it_encodes()
    {
        var tonemap = _videoTranscode with { VideoRange = "SDR", Transforms = [.. _videoTranscode.Transforms, TransformKind.Tonemap] };

        Assert.True(ExecutablePlan.IsTranscode(tonemap));
        Assert.False(ExecutablePlan.IsTranscode(tonemap with { VideoRange = "HDR10" }));
        Assert.False(ExecutablePlan.IsTranscode(tonemap with { VideoRange = null }));
        Assert.False(ExecutablePlan.IsTranscode(tonemap with { Transforms = _videoTranscode.Transforms }));
        Assert.False(ExecutablePlan.IsTranscode(tonemap with { Transforms = [.. _audioTranscode.Transforms, TransformKind.Tonemap] }));
    }

    [Fact]
    public void A_subtitle_goes_beside_the_stream_or_into_the_video_it_encodes()
    {
        var external = _audioTranscode with
        {
            SubtitleStreamIndex = 2,
            SubtitleDelivery = SubtitleDeliveryMethod.External,
            SubtitleFormat = "vtt",
            Transforms = [.. _audioTranscode.Transforms, TransformKind.ConvertSubtitle, TransformKind.ExtractSubtitle],
        };
        var burn = _videoTranscode with
        {
            SubtitleStreamIndex = 2,
            SubtitleDelivery = SubtitleDeliveryMethod.Burn,
            SubtitleFormat = "PGSSUB",
            Transforms = [.. _videoTranscode.Transforms, TransformKind.BurnInSubtitle],
        };

        Assert.True(ExecutablePlan.IsTranscode(external));
        Assert.False(ExecutablePlan.IsTranscode(external with { SubtitleDelivery = SubtitleDeliveryMethod.Embed }));
        Assert.True(ExecutablePlan.IsTranscode(burn));
        Assert.False(ExecutablePlan.IsTranscode(burn with { SubtitleStreamIndex = null }));
        Assert.False(ExecutablePlan.IsTranscode(burn with { SubtitleDelivery = null }));
        Assert.False(ExecutablePlan.IsTranscode(burn with { Transforms = _videoTranscode.Transforms }));
        Assert.False(ExecutablePlan.IsTranscode(burn with { Transforms = [.. _audioTranscode.Transforms, TransformKind.BurnInSubtitle] }));
    }

    [Fact]
    public void A_progressive_output_is_what_hls_would_be_in_a_container_of_its_own()
    {
        var film = _videoTranscode with { Protocol = StreamingProtocol.Http, Container = "ts" };
        var track = _trackTranscode with { Protocol = StreamingProtocol.Http, Container = "aac" };

        Assert.True(ExecutablePlan.IsProgressive(film));
        Assert.True(ExecutablePlan.IsProgressive(film with { Container = "mkv" }));
        Assert.True(ExecutablePlan.IsProgressive(_filmRemux with { Protocol = StreamingProtocol.Http, Container = "ts" }));
        Assert.False(ExecutablePlan.IsProgressive(film with { Container = "mp4" }));
        Assert.False(ExecutablePlan.IsProgressive(film with { Protocol = StreamingProtocol.Hls }));
        Assert.False(ExecutablePlan.IsProgressive(film with { VideoCodec = "hevc" }));
        Assert.False(ExecutablePlan.IsProgressive(film with { Method = PlaybackMethod.DirectPlay }));
        Assert.True(ExecutablePlan.IsProgressive(track));
        Assert.True(ExecutablePlan.IsProgressive(track with { Container = "ts" }));
        Assert.False(ExecutablePlan.IsProgressive(track with { Container = "mkv" }));

        // An ADTS stream holds AAC only.
        Assert.True(ExecutablePlan.IsProgressive(track with { AudioCodec = "ac3", Container = "ts" }));
        Assert.False(ExecutablePlan.IsProgressive(track with { AudioCodec = "ac3" }));
    }

    [Fact]
    public void Each_route_of_a_session_has_its_plans_and_a_direct_play_has_none()
    {
        PlaybackExecutionPlan[] hls = [_filmRemux, _videoTranscode, _audioTranscode, _trackRemux, _trackTranscode];

        Assert.All(hls, plan =>
        {
            Assert.True(ExecutablePlan.IsHls(plan));
            Assert.False(ExecutablePlan.IsProgressive(plan));
            Assert.True(ExecutablePlan.IsSessionOutput(plan));
            Assert.True(ExecutablePlan.IsSessionOutput(plan with { Protocol = StreamingProtocol.Http, Container = "ts" }));
            Assert.False(ExecutablePlan.IsSessionOutput(plan with { Method = PlaybackMethod.DirectPlay }));
        });
        Assert.False(ExecutablePlan.IsSessionOutput(null));
    }
}
