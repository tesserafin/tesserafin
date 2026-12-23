namespace Tesserafin.Playback.Decision;

/// <summary>
/// The shape of the output a <see cref="PlaybackDecision"/> produces.
/// </summary>
/// <param name="Container">The normalized output container name, or <see langword="null"/> if not applicable.</param>
/// <param name="VideoCodec">The normalized output video codec, or <see langword="null"/> if not applicable.</param>
/// <param name="AudioCodec">The normalized output audio codec, or <see langword="null"/> if not applicable.</param>
/// <param name="Resolution">The output resolution, or <see langword="null"/> if not applicable/unchanged.</param>
/// <param name="VideoRange">The normalized output video range type, or <see langword="null"/> if not applicable/unchanged.</param>
/// <param name="AudioChannels">The output audio channel count, or <see langword="null"/> if not applicable/unchanged.</param>
/// <param name="TotalBitrate">
/// The output's overall bitrate ceiling, or <see langword="null"/> if not applicable or unbounded. Set
/// only when transcoding: the lower of the request's own limit
/// (<see cref="PlaybackConstraints.MaxBitrate"/>) and the sum of <see cref="VideoBitrate"/> and
/// <see cref="AudioBitrate"/>, when both are known.
/// </param>
/// <param name="VideoBitrate">
/// The output video stream's bitrate ceiling, or <see langword="null"/> if not applicable or unbounded.
/// Set only when the video is transcoded: the lower of the output profile's
/// <see cref="PlaybackOutputProfile.MaxVideoBitrate"/> and the target codec's
/// <see cref="VideoCodecCapability.MaxBitrate"/>.
/// </param>
/// <param name="AudioBitrate">
/// The output audio stream's bitrate ceiling, or <see langword="null"/> if not applicable or unbounded.
/// Set only when the audio is transcoded: the lower of the output profile's
/// <see cref="PlaybackOutputProfile.MaxAudioBitrate"/> and the target codec's
/// <see cref="AudioCodecCapability.MaxBitrate"/>.
/// </param>
/// <param name="Protocol">
/// The transport protocol this output is delivered over: the one of the output profile it was produced
/// for, and <see cref="StreamingProtocol.Http"/> when there is none.
/// </param>
/// <param name="SubtitleFormat">
/// The format in which the client receives the selected subtitle, or <see langword="null"/> if not
/// applicable or no subtitle is selected.
/// </param>
public sealed record OutputSpec(
    string? Container,
    string? VideoCodec,
    string? AudioCodec,
    Resolution? Resolution,
    string? VideoRange,
    int? AudioChannels,
    int? TotalBitrate,
    int? VideoBitrate,
    int? AudioBitrate,
    StreamingProtocol Protocol,
    string? SubtitleFormat)
{
    /// <summary>
    /// An output spec with no fields set, used for non-viable decisions.
    /// </summary>
    public static readonly OutputSpec Empty = new(null, null, null, null, null, null, null, null, null, StreamingProtocol.Http, null);
}
