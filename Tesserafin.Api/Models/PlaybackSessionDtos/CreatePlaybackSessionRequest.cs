using System;
using Tesserafin.Playback.Decision;

namespace Tesserafin.Api.Models.PlaybackSessionDtos;

/// <summary>
/// Request body for creating a playback session, or for replacing the one <see cref="PlaySessionId"/> names.
/// </summary>
/// <param name="ItemId">The item to plan playback for.</param>
/// <param name="UserId">The requesting user.</param>
/// <param name="Capabilities">What the client can decode, and what it wants produced when the server must transcode.</param>
/// <param name="Constraints">The limits and preferences of this request: playback methods, bitrate, tracks, subtitles.</param>
/// <param name="MediaSourceId">Optional. A specific media source id, if playing an alternate version.</param>
/// <param name="PlaySessionId">
/// Optional. The client-facing play session id. At most one session is kept per play session id:
/// creating with the same id again replaces that session's plan and request.
/// </param>
/// <param name="PlaybackAttemptId">
/// Optional and opaque. Identifies one attempt to play something: the client generates it when the attempt
/// starts and sends the same value on every request of that attempt, retries included. It appears in the
/// server's log and gives access to nothing. At most 128 characters, without control characters.
/// </param>
public sealed record CreatePlaybackSessionRequest(
    Guid ItemId,
    Guid UserId,
    ClientCapabilities Capabilities,
    PlaybackConstraints Constraints,
    string? MediaSourceId = null,
    string? PlaySessionId = null,
    string? PlaybackAttemptId = null)
    : PlaybackPlanRequestBase(ItemId, UserId, Capabilities, Constraints, MediaSourceId, PlaybackAttemptId);
