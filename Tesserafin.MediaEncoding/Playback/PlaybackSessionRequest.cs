using System;
using System.Collections.Generic;
using Tesserafin.Model.Dto;
using Tesserafin.Playback.Decision;

namespace Tesserafin.MediaEncoding.Playback;

/// <summary>
/// What a client asks to play, with what the server resolved for it: the item, its sources and the caller.
/// </summary>
/// <param name="Kind">Whether an audio or a video output is planned.</param>
/// <param name="ItemId">The item to play.</param>
/// <param name="UserId">The user the session belongs to.</param>
/// <param name="DeviceId">The device that asks, when it is known.</param>
/// <param name="MediaSources">The sources of the item this user can play.</param>
/// <param name="MediaSourceId">The only source to plan on, or <see langword="null"/> for any of them.</param>
/// <param name="Capabilities">What the client declared it can play.</param>
/// <param name="Constraints">What the client allows.</param>
/// <param name="LiveStreamId">
/// The stream opened for this session when the item is a Live TV channel or a recording still being
/// written: the only source it can then be planned on.
/// </param>
public sealed record PlaybackSessionRequest(
    MediaKind Kind,
    Guid ItemId,
    Guid UserId,
    string? DeviceId,
    IReadOnlyList<MediaSourceInfo> MediaSources,
    string? MediaSourceId,
    ClientCapabilities Capabilities,
    PlaybackConstraints Constraints,
    string? LiveStreamId = null);
