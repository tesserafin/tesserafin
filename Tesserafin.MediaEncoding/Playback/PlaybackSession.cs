using System;
using System.Linq;
using Tesserafin.Model.Dto;

namespace Tesserafin.MediaEncoding.Playback;

/// <summary>
/// A playback session: what its client asked for and what this server decided. It holds no transcoding
/// job and no process.
/// </summary>
/// <param name="Id">The session identifier.</param>
/// <param name="PlaySessionId">The play session id its client chose, when it sent one.</param>
/// <param name="Request">What the client asked for.</param>
/// <param name="Plan">What was decided for it. The media routes of the session serve this plan and nothing else.</param>
/// <param name="CreatedAt">When the session was first created.</param>
/// <param name="UpdatedAt">When the session was last created, planned again or used.</param>
/// <param name="PlaybackAttemptId">
/// The identifier the client gave this start of playback, when it sent one. One attempt spans several
/// requests, its retries included, and a session can outlive several attempts. For diagnostics only: it
/// authorizes nothing, finds no session and decides nothing.
/// </param>
public sealed record PlaybackSession(
    PlaybackSessionId Id,
    string? PlaySessionId,
    PlaybackSessionRequest Request,
    PlaybackPlan Plan,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? PlaybackAttemptId = null)
{
    /// <summary>
    /// Gets the media source the plan selected.
    /// </summary>
    public MediaSourceInfo? Source => Request.MediaSources.FirstOrDefault(source => string.Equals(source.Id, Plan.Execution.SourceId, StringComparison.Ordinal));
}
