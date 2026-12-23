using System;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// A planned playback session: the resulting plan and when it was created/last updated.
/// Holds no transcoding-job or process state.
/// </summary>
/// <param name="Id">The session identifier.</param>
/// <param name="Kind">Whether this is an audio or video session.</param>
/// <param name="PlaySessionId">
/// The client-supplied play session id this session is tied to, when known.
/// </param>
/// <param name="Request">The request the current <paramref name="Plan"/> was produced from.</param>
/// <param name="Plan">The current playback plan.</param>
/// <param name="CreatedAt">When the session was first created.</param>
/// <param name="UpdatedAt">When the session was last created, re-planned or used.</param>
/// <param name="PlaybackAttemptId">
/// The opaque, client-supplied identifier of the playback attempt that produced this session, or
/// <see langword="null"/> when the client sent none (#43). An attempt spans several requests, its
/// retries included, unlike the per-request <c>RequestId</c> of issue #42; a session can outlive
/// several attempts. Diagnostic only: it authorizes nothing, finds no session and decides nothing.
/// </param>
public sealed record PlaybackSession(
    PlaybackSessionId Id,
    PlaybackMediaKind Kind,
    string? PlaySessionId,
    PlaybackSessionRequest Request,
    PlaybackPlan Plan,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? PlaybackAttemptId = null);
