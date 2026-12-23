namespace Tesserafin.Playback.Decision;

/// <summary>
/// The code of one fact behind a playback decision. Most members name a limit the source does not meet;
/// the others, from <see cref="StreamCopyable"/> on, name what was decided.
/// </summary>
/// <remarks>
/// The members that name a limit have the same names as those of
/// <c>Tesserafin.Model.Session.TranscodeReason</c>.
/// </remarks>
public enum ReasonCode
{
    /// <summary>
    /// The source container is not one the client can play.
    /// </summary>
    ContainerNotSupported,

    /// <summary>
    /// The video codec is not one the client can decode.
    /// </summary>
    VideoCodecNotSupported,

    /// <summary>
    /// The audio codec is not one the client can decode.
    /// </summary>
    AudioCodecNotSupported,

    /// <summary>
    /// The subtitle codec/format is not one the client can render.
    /// </summary>
    SubtitleCodecNotSupported,

    /// <summary>
    /// The audio track is stored externally to the source, which the client/method cannot use.
    /// </summary>
    AudioIsExternal,

    /// <summary>
    /// A secondary audio track is not supported.
    /// </summary>
    SecondaryAudioNotSupported,

    /// <summary>
    /// The source has more streams than the client/method allows.
    /// </summary>
    StreamCountExceedsLimit,

    /// <summary>
    /// The video codec profile is not one the client supports.
    /// </summary>
    VideoProfileNotSupported,

    /// <summary>
    /// The video range type (for example HDR10, Dolby Vision) is not one the client supports.
    /// </summary>
    VideoRangeTypeNotSupported,

    /// <summary>
    /// The video codec tag is not one the client supports.
    /// </summary>
    VideoCodecTagNotSupported,

    /// <summary>
    /// The video codec level exceeds what the client supports.
    /// </summary>
    VideoLevelNotSupported,

    /// <summary>
    /// The video resolution exceeds what the client supports.
    /// </summary>
    VideoResolutionNotSupported,

    /// <summary>
    /// The video bit depth exceeds what the client supports.
    /// </summary>
    VideoBitDepthNotSupported,

    /// <summary>
    /// The video framerate exceeds what the client supports.
    /// </summary>
    VideoFramerateNotSupported,

    /// <summary>
    /// The video rotation metadata is not one the client supports.
    /// </summary>
    VideoRotationNotSupported,

    /// <summary>
    /// The video's reference frame count exceeds what the client supports.
    /// </summary>
    RefFramesNotSupported,

    /// <summary>
    /// Anamorphic video is not supported by the client.
    /// </summary>
    AnamorphicVideoNotSupported,

    /// <summary>
    /// Interlaced video is not supported by the client.
    /// </summary>
    InterlacedVideoNotSupported,

    /// <summary>
    /// The audio channel count exceeds what the client supports.
    /// </summary>
    AudioChannelsNotSupported,

    /// <summary>
    /// The audio codec profile is not one the client supports.
    /// </summary>
    AudioProfileNotSupported,

    /// <summary>
    /// The audio sample rate exceeds what the client supports.
    /// </summary>
    AudioSampleRateNotSupported,

    /// <summary>
    /// The audio bit depth exceeds what the client supports.
    /// </summary>
    AudioBitDepthNotSupported,

    /// <summary>
    /// The container's overall bitrate exceeds the configured limit.
    /// </summary>
    ContainerBitrateExceedsLimit,

    /// <summary>
    /// The video bitrate exceeds what the client or a configured limit supports.
    /// </summary>
    VideoBitrateNotSupported,

    /// <summary>
    /// The audio bitrate exceeds what the client or a configured limit supports.
    /// </summary>
    AudioBitrateNotSupported,

    /// <summary>
    /// The video stream's technical information could not be determined.
    /// </summary>
    UnknownVideoStreamInfo,

    /// <summary>
    /// The audio stream's technical information could not be determined.
    /// </summary>
    UnknownAudioStreamInfo,

    /// <summary>
    /// Direct play was attempted but failed for a reason not otherwise categorized.
    /// </summary>
    DirectPlayError,

    /// <summary>
    /// A stream was evaluated and found copyable without re-encoding.
    /// </summary>
    StreamCopyable,

    /// <summary>
    /// A media source was selected as the one to play back.
    /// </summary>
    SourceSelected,

    /// <summary>
    /// A playback method was chosen as the final decision.
    /// </summary>
    MethodChosen,

    /// <summary>
    /// Subtitles must be burned into the video image as part of this decision.
    /// </summary>
    SubtitleBurnInRequired,

    /// <summary>
    /// A text subtitle stream was re-encoded from its source format into a different format the
    /// client can render, without burning it into the video image.
    /// </summary>
    SubtitleFormatConverted,

    /// <summary>
    /// The audio must be downmixed to fewer channels as part of this decision.
    /// </summary>
    DownmixRequired,

    /// <summary>
    /// The video must be tonemapped from HDR to SDR as part of this decision.
    /// </summary>
    TonemapRequired,

    /// <summary>
    /// No viable playback plan could be produced for the request.
    /// </summary>
    NoViablePlan,

    /// <summary>
    /// The client declared no <see cref="PlaybackOutputProfile"/> for the requested media kind, so the
    /// engine used its own default target.
    /// </summary>
    OutputProfileFallbackUsed,

    /// <summary>
    /// The request named a media source the item does not have. A source that exists but cannot be played
    /// gives its own reasons instead. The engine falls back to another source in neither case.
    /// </summary>
    RequestedSourceNotFound,
}
