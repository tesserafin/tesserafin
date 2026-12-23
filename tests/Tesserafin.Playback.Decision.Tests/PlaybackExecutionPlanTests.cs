using Xunit;

namespace Tesserafin.Playback.Decision.Tests;

/// <summary>
/// What an execution plan takes from a decision, and the decisions that leave none.
/// </summary>
public static class PlaybackExecutionPlanTests
{
    private static readonly SelectedStreams Streams = new(
        Video: 0,
        Audio: 1,
        Subtitle: new SelectedSubtitle(2, SubtitleDeliveryMethod.External));

    private static readonly OutputSpec Output = new(
        Container: "mp4",
        VideoCodec: "h264",
        AudioCodec: "aac",
        Resolution: new Resolution(1920, 1080),
        VideoRange: "SDR",
        AudioChannels: 2,
        TotalBitrate: 8_000_000,
        VideoBitrate: 6_000_000,
        AudioBitrate: 2_000_000,
        Protocol: StreamingProtocol.Hls,
        SubtitleFormat: "srt");

    private static readonly ReasonNode Reasoning = ReasonNode.Leaf(ReasonCode.MethodChosen, ReasonOutcome.Chosen, ReasonSubject.Method());

    [Fact]
    public static void Copies_every_value_of_the_decision()
    {
        TransformKind[] transforms = [TransformKind.TranscodeVideo, TransformKind.TranscodeAudio];

        var plan = PlaybackExecutionPlan.From(PlaybackDecision.Transcode("source-1", Streams, Output, transforms, Reasoning, engineVersion: 6));

        Assert.Equal(
            new PlaybackExecutionPlan(
                Method: PlaybackMethod.Transcode,
                SourceId: "source-1",
                Container: "mp4",
                Protocol: StreamingProtocol.Hls,
                VideoStreamIndex: 0,
                VideoCodec: "h264",
                VideoBitrate: 6_000_000,
                Resolution: new Resolution(1920, 1080),
                VideoRange: "SDR",
                AudioStreamIndex: 1,
                AudioCodec: "aac",
                AudioBitrate: 2_000_000,
                AudioChannels: 2,
                TotalBitrate: 8_000_000,
                SubtitleStreamIndex: 2,
                SubtitleDelivery: SubtitleDeliveryMethod.External,
                SubtitleFormat: "srt",
                Transforms: transforms),
            plan);
    }

    [Fact]
    public static void Names_no_subtitle_when_the_decision_selects_none()
    {
        var plan = PlaybackExecutionPlan.From(PlaybackDecision.DirectPlay(
            "source-1",
            Streams with { Subtitle = null },
            Output with { SubtitleFormat = null },
            Reasoning,
            engineVersion: 6));

        Assert.NotNull(plan);
        Assert.Null(plan.SubtitleStreamIndex);
        Assert.Null(plan.SubtitleDelivery);
        Assert.Null(plan.SubtitleFormat);
        Assert.Empty(plan.Transforms);
    }

    [Fact]
    public static void A_decision_that_is_not_viable_leaves_no_plan()
        => Assert.Null(PlaybackExecutionPlan.From(PlaybackDecision.NotViable(PlaybackMethod.Transcode, TestFixtures.SampleNoViablePlanReasoning(), engineVersion: 6)));

    [Fact]
    public static void A_decision_without_a_stream_leaves_no_plan()
        => Assert.Null(PlaybackExecutionPlan.From(PlaybackDecision.DirectPlay("source-1", SelectedStreams.None, Output, Reasoning, engineVersion: 6)));

    [Fact]
    public static void A_decision_without_a_container_leaves_no_plan()
        => Assert.Null(PlaybackExecutionPlan.From(PlaybackDecision.DirectPlay("source-1", Streams, Output with { Container = null }, Reasoning, engineVersion: 6)));
}
