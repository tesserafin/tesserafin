using System.Collections.Generic;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// The playback sessions clients opened, on top of <see cref="IPlaybackSessionPlanner"/> decisions.
/// A session ends when its client deletes it, when the token of its device is revoked, or when
/// nothing has used it for hours. A transcoding job that ends does not end its session: FFmpeg
/// often finishes long before playback does, and a seek replaces the job.
/// </summary>
public interface IPlaybackSessionManager
{
    /// <summary>
    /// Plans and stores a new session.
    /// </summary>
    /// <param name="request">The request to plan.</param>
    /// <param name="playSessionId">
    /// The client-facing play session id, when known. A user has at most one session per play
    /// session id: creating with the same id again replaces that session's plan and request.
    /// </param>
    /// <param name="playbackAttemptId">
    /// Issue #43. The opaque, client-supplied identifier of the playback ATTEMPT this call belongs
    /// to, or <c>null</c> when the client sent none. Recorded on the resulting session for
    /// diagnostics only — never used to look a session up, never an authorization input. Stable
    /// across the several requests (and retries) of one attempt, unlike the per-request
    /// <c>RequestId</c> of issue #42 and unlike <paramref name="playSessionId"/>, which can outlive
    /// several attempts.
    /// </param>
    /// <returns>The created (or updated) session, or <c>null</c> if no viable plan exists.</returns>
    PlaybackSession? Create(PlaybackSessionRequest request, string? playSessionId = null, string? playbackAttemptId = null);

    /// <summary>
    /// Re-plans an existing session with a new request, replacing its stored plan. A request that
    /// cannot be planned leaves the session as it is.
    /// </summary>
    /// <param name="id">The session to patch.</param>
    /// <param name="request">The new request to plan.</param>
    /// <param name="playbackAttemptId">
    /// Issue #43. The attempt id the client resent with this re-plan. A <c>PUT</c> mid-attempt
    /// carries the SAME value the original <c>POST</c> did, which is exactly what makes the two
    /// requests joinable; a new attempt carries a new value. <c>null</c> leaves whatever the
    /// session already recorded untouched, so a client that omits the field on a re-plan does not
    /// silently erase the correlation established at creation.
    /// </param>
    /// <returns>The updated session, or <c>null</c> if the session does not exist or no viable plan exists.</returns>
    PlaybackSession? Patch(PlaybackSessionId id, PlaybackSessionRequest request, string? playbackAttemptId = null);

    /// <summary>
    /// Records that a session is still in use, so that it does not expire while it is being played.
    /// </summary>
    /// <param name="id">The session; an unknown one is ignored.</param>
    void Touch(PlaybackSessionId id);

    /// <summary>
    /// Removes a session.
    /// </summary>
    /// <param name="id">The session to remove.</param>
    /// <returns><c>true</c> if a session was removed; <c>false</c> if it did not exist.</returns>
    bool Delete(PlaybackSessionId id);

    /// <summary>
    /// Gets a session by id.
    /// </summary>
    /// <param name="id">The session to look up.</param>
    /// <returns>The session, or <c>null</c> if it does not exist.</returns>
    PlaybackSession? Get(PlaybackSessionId id);

    /// <summary>
    /// Gets a snapshot of all current sessions, for diagnostics.
    /// </summary>
    /// <returns>The current sessions.</returns>
    IReadOnlyList<PlaybackSession> GetAll();
}
