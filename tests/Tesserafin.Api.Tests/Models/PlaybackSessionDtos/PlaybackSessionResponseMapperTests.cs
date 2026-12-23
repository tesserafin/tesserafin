using Tesserafin.Api.Models.PlaybackSessionDtos;
using Tesserafin.MediaEncoding.Tests.Playback;
using Tesserafin.Playback.Decision;
using Xunit;

namespace Tesserafin.Api.Tests.Models.PlaybackSessionDtos;

/// <summary>
/// A client is told what the engine decided, as it decided it.
/// </summary>
public sealed class PlaybackSessionResponseMapperTests
{
    [Fact]
    public void Map_CopiesTheDecisionAndListsEachReasonOnce()
    {
        // Two different transcodes are rejected for the same reason; the client reads it once, where it
        // comes first.
        var range = ReasonNode.Leaf(ReasonCode.VideoRangeTypeNotSupported, ReasonOutcome.Rejected, ReasonSubject.Method());
        var codec = new ReasonNode(ReasonCode.VideoCodecNotSupported, ReasonOutcome.Rejected, ReasonSubject.Method(), null, [range]);
        var decision = PlaybackDecision.Transcode(
            "film",
            new SelectedStreams(Video: 0, Audio: 2, new SelectedSubtitle(3, SubtitleDeliveryMethod.Hls)),
            new OutputSpec("mp4", "h264", "aac", new Resolution(1920, 1080), "SDR", 6, 8_000_000, 7_500_000, 500_000, StreamingProtocol.Hls, "vtt"),
            [TransformKind.TranscodeVideo, TransformKind.Tonemap],
            new ReasonNode(ReasonCode.MethodChosen, ReasonOutcome.Chosen, ReasonSubject.Method(), null, [range, codec]),
            engineVersion: 6);
        var session = SampleSessions.Session(
            SampleSessions.Request() with { Kind = MediaKind.Audio },
            SampleSessions.Of(decision),
            playbackAttemptId: "attempt-7f3a");

        var response = PlaybackSessionResponseMapper.Map(session);

        Assert.Equal(session.Id.Value, response.Id);
        Assert.Equal(MediaKind.Audio, response.Kind);
        Assert.Equal(6, response.DecisionVersion);
        Assert.Equal(PlaybackMethod.Transcode, response.Method);
        Assert.Equal(decision.Output, response.Output);
        Assert.Equal(decision.SelectedStreams, response.SelectedStreams);
        Assert.Equal(decision.Transforms, response.Transforms);
        Assert.Equal([ReasonCode.MethodChosen, ReasonCode.VideoRangeTypeNotSupported, ReasonCode.VideoCodecNotSupported], response.Reasons);
        Assert.Equal(session.CreatedAt, response.CreatedAt);
        Assert.Equal(session.UpdatedAt, response.UpdatedAt);
        Assert.Equal("attempt-7f3a", response.PlaybackAttemptId);
    }
}
