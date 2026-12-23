using System;
using Tesserafin.MediaEncoding.Playback;
using Tesserafin.Model.Dto;
using Tesserafin.Playback.Decision;
using Tesserafin.Playback.Execution;

namespace Tesserafin.MediaEncoding.Tests.Playback;

/// <summary>
/// Sessions for the tests that need one and do not care how it was planned. The test projects of the API
/// and of the server compile this file too.
/// </summary>
internal static class SampleSessions
{
    private static readonly SelectedStreams _streams = new(Video: 0, Audio: 1, Subtitle: null);
    private static readonly ReasonNode _reasoning = ReasonNode.Leaf(ReasonCode.MethodChosen, ReasonOutcome.Chosen, ReasonSubject.Method());
    private static readonly OutputSpec _output = OutputSpec.Empty with { Container = "mp4", VideoCodec = "h264", AudioCodec = "aac" };

    /// <summary>
    /// Gets the plan of a film played as it is.
    /// </summary>
    public static PlaybackPlan DirectPlay { get; } = Of(PlaybackDecision.DirectPlay("film", _streams, _output, _reasoning, engineVersion: 6));

    /// <summary>
    /// Gets the plan of a film whose sound is encoded.
    /// </summary>
    public static PlaybackPlan Transcode { get; } = Of(PlaybackDecision.Transcode(
        "film",
        _streams,
        _output with { Protocol = StreamingProtocol.Hls },
        [TransformKind.CopyVideo, TransformKind.TranscodeAudio],
        _reasoning,
        engineVersion: 6));

    // The plan of a decision.
    public static PlaybackPlan Of(PlaybackDecision decision) => new(decision, PlaybackExecutionPlanBuilder.Build(decision));

    // What a client that declares nothing asks for.
    public static PlaybackSessionRequest Request(Guid userId = default, Guid itemId = default, string? deviceId = null, string? liveStreamId = null, params MediaSourceInfo[] sources)
        => new(
            MediaKind.Video,
            itemId,
            userId,
            deviceId,
            sources,
            null,
            new ClientCapabilities(new DecodeCapabilities([], [], [], [], SupportsHls: false, SupportsDash: false), []),
            new PlaybackConstraints(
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
                StartTimeTicks: 0),
            liveStreamId);

    // A session that plays its film as it is.
    public static PlaybackSession Session(PlaybackSessionRequest? request = null, PlaybackPlan? plan = null, string? playSessionId = null, string? playbackAttemptId = null)
        => new(
            PlaybackSessionId.NewId(),
            playSessionId,
            request ?? Request(),
            plan ?? DirectPlay,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch.AddMinutes(1),
            playbackAttemptId);
}
