using Tesserafin.Playback.Decision;

namespace Tesserafin.Api.Models.PlaybackSessionDtos;

/// <summary>
/// Where a client reads the stream of a planned playback session. No URL here carries a credential: the
/// client authenticates each request with its own session or with a playback capability.
/// </summary>
/// <param name="Url">The URL of the stream, relative to the server's base URL.</param>
/// <param name="Protocol">How the stream is delivered.</param>
/// <param name="SubtitleUrl">
/// The URL of the selected subtitle when it is delivered beside the stream
/// (<see cref="SubtitleDeliveryMethod.External"/>), otherwise <see langword="null"/>.
/// </param>
/// <param name="Container">
/// The container of the stream <see cref="Url"/> serves. For <see cref="StreamingProtocol.Hls"/>, the
/// container of the segments, not of the playlist. <see langword="null"/> when the stream has none.
/// </param>
/// <param name="MimeType">
/// The content type to announce to a player for <see cref="Url"/>: the one the server sends with it. For
/// <see cref="StreamingProtocol.Hls"/>, the type of the playlist. <see langword="null"/> when the
/// container is unknown or has no registered type.
/// </param>
public sealed record PlaybackSessionStreamDescriptor(
    string Url,
    StreamingProtocol Protocol,
    string? SubtitleUrl,
    string? Container,
    string? MimeType);
