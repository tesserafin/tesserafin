using System.Collections.Generic;

namespace Tesserafin.MediaEncoding.Playback;

/// <summary>
/// The playback sessions clients opened. A session ends when its client deletes it, when the token of
/// its device is revoked, or when nothing has used it for hours. A transcoding job that ends does not end
/// its session: FFmpeg often finishes long before playback does, and a seek replaces the job.
/// </summary>
public interface IPlaybackSessionManager
{
    /// <summary>
    /// Stores a planned session.
    /// </summary>
    /// <param name="request">What the client asked for.</param>
    /// <param name="plan">What was decided for it.</param>
    /// <param name="playSessionId">
    /// The play session id the client chose, when it sent one. A user has at most one session per play
    /// session id: creating with the same id again replaces that session's request and plan.
    /// </param>
    /// <param name="playbackAttemptId">
    /// The identifier the client gave this start of playback (<see cref="PlaybackSession.PlaybackAttemptId"/>).
    /// </param>
    /// <returns>The created or replaced session.</returns>
    PlaybackSession Create(PlaybackSessionRequest request, PlaybackPlan plan, string? playSessionId = null, string? playbackAttemptId = null);

    /// <summary>
    /// Replaces the request and the plan of a session.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="request">What the client asks for now.</param>
    /// <param name="plan">What was decided for it.</param>
    /// <param name="playbackAttemptId">
    /// The identifier of the attempt this request belongs to; <see langword="null"/> keeps the recorded one.
    /// </param>
    /// <returns>The replaced session, or <see langword="null"/> if it does not exist.</returns>
    PlaybackSession? Replace(PlaybackSessionId id, PlaybackSessionRequest request, PlaybackPlan plan, string? playbackAttemptId = null);

    /// <summary>
    /// Records that a session is still in use, so that it does not expire while it is being played.
    /// </summary>
    /// <param name="id">The session; an unknown one is ignored.</param>
    void Touch(PlaybackSessionId id);

    /// <summary>
    /// Removes a session.
    /// </summary>
    /// <param name="id">The session to remove.</param>
    /// <returns><see langword="true"/> if a session was removed; <see langword="false"/> if it did not exist.</returns>
    bool Delete(PlaybackSessionId id);

    /// <summary>
    /// Gets a session.
    /// </summary>
    /// <param name="id">The session to look up.</param>
    /// <returns>The session, or <see langword="null"/> if it does not exist.</returns>
    PlaybackSession? Get(PlaybackSessionId id);

    /// <summary>
    /// Gets a snapshot of all current sessions, for diagnostics.
    /// </summary>
    /// <returns>The current sessions.</returns>
    IReadOnlyList<PlaybackSession> GetAll();
}
