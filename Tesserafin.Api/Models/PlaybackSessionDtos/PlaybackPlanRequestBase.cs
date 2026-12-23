using System;
using Tesserafin.Playback.Decision;

namespace Tesserafin.Api.Models.PlaybackSessionDtos;

/// <summary>
/// The fields shared by <see cref="CreatePlaybackSessionRequest"/> and
/// <see cref="ReplacePlaybackSessionRequest"/>: what to plan, for whom, and under what capabilities and
/// constraints. What the server resolves by itself, such as the media sources, is not part of the request.
/// </summary>
/// <param name="ItemId">The item to plan playback for.</param>
/// <param name="UserId">The requesting user.</param>
/// <param name="Capabilities">What the client can decode, and what it wants produced when the server must transcode.</param>
/// <param name="Constraints">The limits and preferences of this request: playback methods, bitrate, tracks, subtitles.</param>
/// <param name="MediaSourceId">Optional. A specific media source id, if playing an alternate version.</param>
/// <param name="PlaybackAttemptId">
/// Optional and opaque. Identifies one attempt to play something: the client generates it when the attempt
/// starts and sends the same value on every request of that attempt, retries included. It appears in the
/// server's log and gives access to nothing. At most 128 characters, without control characters.
/// </param>
public abstract record PlaybackPlanRequestBase(
    Guid ItemId,
    Guid UserId,
    ClientCapabilities Capabilities,
    PlaybackConstraints Constraints,
    string? MediaSourceId = null,
    string? PlaybackAttemptId = null);
