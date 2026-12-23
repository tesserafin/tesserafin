using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Session;
using Tesserafin.Extensions;

namespace Tesserafin.MediaEncoding.Playback;

/// <summary>
/// Why a <see cref="PlaybackSession"/> was removed, as the removal line in the log says it.
/// </summary>
internal enum PlaybackSessionRemovalReason
{
    /// <summary>The client deleted the session.</summary>
    HttpDelete,

    /// <summary>Nothing had used the session for hours (<see cref="PlaybackSessionManager.SweepExpired"/>).</summary>
    TtlSweep,

    /// <summary>The token of the session's device was revoked (<see cref="IDeviceLoggedOutSource.DeviceLoggedOut"/>, #413).</summary>
    DeviceLoggedOut,
}

/// <inheritdoc cref="IPlaybackSessionManager"/>
public sealed class PlaybackSessionManager : IPlaybackSessionManager, IDisposable
{
    // The end of a session whose client never deleted it: it crashed, or the browser was closed.
    // Generous on purpose: a paused film asks for nothing for hours.
    private static readonly TimeSpan ExpiryTtl = TimeSpan.FromHours(6);
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(30);

    private readonly PlaybackSessionLiveStreams? _liveStreams;
    private readonly IPlaybackSessionPlanner _planner;
    private readonly ITranscodeManager _transcodeManager;
    private readonly IDeviceLoggedOutSource? _deviceLogouts;
    private readonly IV2PlanStore _v2PlanStore;
    private readonly ILogger<PlaybackSessionManager> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly object _lock = new();
    private readonly Dictionary<PlaybackSessionId, PlaybackSession> _sessions = new();
    private readonly Dictionary<string, PlaybackSessionId> _byPlaySessionId = new(StringComparer.OrdinalIgnoreCase);

    private readonly Timer _sweepTimer;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaybackSessionManager"/> class.
    /// </summary>
    /// <param name="planner">Instance of the <see cref="IPlaybackSessionPlanner"/> interface.</param>
    /// <param name="transcodeManager">Instance of the <see cref="ITranscodeManager"/> interface.</param>
    /// <param name="deviceLogouts">Tells which devices lost their token; their sessions end with it.</param>
    /// <param name="v2PlanStore">
    /// PR115a: retains the AUTHORITATIVE v2 plan (<see cref="V2PlanRecord"/>) <paramref name="planner"/>
    /// publishes when a <see cref="Create"/>/<see cref="Patch"/> call is served by v2, keyed by the
    /// resulting session id. Defaults to a no-op instance when not supplied, so every
    /// pre-PR115a call site - including existing test constructors - keeps compiling and behaving
    /// exactly as before: no authoritative record is ever retained.
    /// </param>
    /// <param name="logger">
    /// Receives one line per removal, with its <see cref="PlaybackSessionRemovalReason"/>, and one per
    /// replacement: what a session that disappears mid-playback is diagnosed from (issue #71).
    /// </param>
    /// <param name="timeProvider">
    /// The clock behind <c>CreatedAt</c>, <c>UpdatedAt</c> and the expiry; the system's when null.
    /// </param>
    /// <param name="liveStreams">
    /// The Live TV tuner streams sessions opened; every removal path releases the removed session's
    /// one. Optional: without it no session holds a live stream.
    /// </param>
    public PlaybackSessionManager(
        IPlaybackSessionPlanner planner,
        ITranscodeManager transcodeManager,
        IDeviceLoggedOutSource? deviceLogouts = null,
        IV2PlanStore? v2PlanStore = null,
        ILogger<PlaybackSessionManager>? logger = null,
        TimeProvider? timeProvider = null,
        PlaybackSessionLiveStreams? liveStreams = null)
    {
        _liveStreams = liveStreams;
        _logger = logger ?? NullLogger<PlaybackSessionManager>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _planner = planner;
        _transcodeManager = transcodeManager;
        _v2PlanStore = v2PlanStore ?? NoOpV2PlanStore.Instance;
        _deviceLogouts = deviceLogouts;
        if (_deviceLogouts is not null)
        {
            _deviceLogouts.DeviceLoggedOut += OnDeviceLoggedOut;
        }

        _sweepTimer = new Timer(_ => SweepExpired(_timeProvider.GetUtcNow()), null, SweepInterval, SweepInterval);
    }

    /// <inheritdoc/>
    public PlaybackSession? Create(PlaybackSessionRequest request, string? playSessionId = null, string? playbackAttemptId = null)
    {
        PlaybackPlan? plan;
        V2PlanRecord? v2Captured;
        using (_v2PlanStore.BeginCapture())
        {
            plan = Plan(request);
            v2Captured = _v2PlanStore.TakeCaptured();
        }

        if (plan is null)
        {
            return null;
        }

        var session = StoreOrReplace(playSessionId, request, plan, playbackAttemptId);

        // PR115a: same attach-or-remove discipline for the authoritative v2 record. A replan that is
        // no longer authoritative (mode changed, cohort resized) must evict the stale authoritative
        // record, or the session would keep being served a v2 plan its current configuration no
        // longer grants.
        if (v2Captured is not null)
        {
            _v2PlanStore.Attach(session.Id, v2Captured);
        }
        else
        {
            _v2PlanStore.Remove(session.Id);
        }

        return session;
    }

    /// <inheritdoc/>
    public PlaybackSession? Patch(PlaybackSessionId id, PlaybackSessionRequest request, string? playbackAttemptId = null)
    {
        PlaybackPlan? plan;
        V2PlanRecord? v2Captured;
        using (_v2PlanStore.BeginCapture())
        {
            plan = Plan(request);
            v2Captured = _v2PlanStore.TakeCaptured();
        }

        if (plan is null)
        {
            return null;
        }

        // Issue #70, the PUT atomicity guard. The early return above only fires when the LEGACY
        // planner refuses, and it essentially never does on a re-plan: StreamBuilder DEMOTES a
        // request its constraints forbid rather than rejecting it, so `plan` is viable. The v2
        // engine can still refuse (PlaybackExecutionPlanBuilder: NotViable, NoStreamsSelected,
        // MissingOutputContainer), and ShadowPlaybackSessionPlanner publishes that refusal anyway,
        // as a record with a null ExecutionPlan - "v2 was authoritative here and produced nothing
        // executable". A record is only ever published when the effective mode is AUTHORITATIVE
        // (see RunShadow's `if (prepared.Authoritative)`), so this condition IS "authoritative and
        // unexecutable"; a Shadow-mode refusal captures nothing and is unaffected.
        //
        // Attaching that record would destroy the good, executable one the previous Create/Patch
        // left behind, and the session would answer 200 while every subsequent GET Stream fell back
        // to legacy with PlanNotExecutable. Refusing here (the controller maps a null Patch to 422)
        // is the only outcome that keeps the operation ALL-OR-NOTHING: this returns before the
        // _sessions write and before either store's attach-or-remove, and IV2PlanStore.Publish only
        // ever writes into the ambient capture slot - never into the store itself - so nothing at
        // all has been mutated at this point.
        if (v2Captured is { ExecutionPlan: null })
        {
            // #203: id.Value.ToString("N") is PlaybackSessionId.ToString()'s own body projected at the
            // logging boundary - the same 32 hex characters, visible to the analysis.
            _logger.LogInformation(
                "Playback session {SessionId} re-plan refused (authoritative v2 decision {DecisionMethod} produced no executable plan, viable {IsViable}, engine {EngineVersion}) - previous session, plan and v2 record left intact.",
                id.Value.ToString("N"),
                v2Captured.Decision.Method,
                v2Captured.Decision.IsViable,
                v2Captured.Decision.EngineVersion);
            return null;
        }

        PlaybackSession updated;
        lock (_lock)
        {
            if (!_sessions.TryGetValue(id, out var existing))
            {
                return null;
            }

            // Issue #43: a null attempt id on a re-plan means "the client did not resend it",
            // NOT "forget the attempt". Erasing a correlation established at creation because a
            // later request of the SAME attempt omitted the field would defeat the whole point.
            updated = existing with
            {
                Kind = request.Kind,
                Request = request,
                Plan = plan,
                UpdatedAt = _timeProvider.GetUtcNow(),
                PlaybackAttemptId = playbackAttemptId ?? existing.PlaybackAttemptId,
            };
            _sessions[id] = updated;
        }

        // PR113a: attach-or-remove unconditionally (see the matching comment in Create) - a
        // successful Patch with no new capture must evict whatever record was retained from an
        // earlier Create/Patch on this id, not leave it attached to the freshly replanned session.

        // PR115a: same attach-or-remove discipline for the authoritative v2 record. A replan that is
        // no longer authoritative (mode changed, cohort resized) must evict the stale authoritative
        // record, or the session would keep being served a v2 plan its current configuration no
        // longer grants.
        if (v2Captured is not null)
        {
            _v2PlanStore.Attach(updated.Id, v2Captured);
        }
        else
        {
            _v2PlanStore.Remove(updated.Id);
        }

        return updated;
    }

    /// <inheritdoc/>
    public void Touch(PlaybackSessionId id)
    {
        lock (_lock)
        {
            if (_sessions.TryGetValue(id, out var session))
            {
                _sessions[id] = session with { UpdatedAt = _timeProvider.GetUtcNow() };
            }
        }
    }

    /// <inheritdoc/>
    public bool Delete(PlaybackSessionId id)
    {
        lock (_lock)
        {
            return RemoveNoLock(id, PlaybackSessionRemovalReason.HttpDelete);
        }
    }

    /// <inheritdoc/>
    public PlaybackSession? Get(PlaybackSessionId id)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(id, out var session) ? session : null;
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<PlaybackSession> GetAll()
    {
        lock (_lock)
        {
            return _sessions.Values.ToList();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_deviceLogouts is not null)
        {
            _deviceLogouts.DeviceLoggedOut -= OnDeviceLoggedOut;
        }

        _sweepTimer.Dispose();
    }

    /// <summary>
    /// Removes the sessions nothing has used within <see cref="ExpiryTtl"/>. Internal (not private)
    /// so tests can drive it directly instead of depending on the timer's real-time interval.
    /// </summary>
    /// <param name="now">The current time, injected so tests can simulate expiry.</param>
    /// <returns>The number of sessions removed.</returns>
    internal int SweepExpired(DateTimeOffset now)
    {
        lock (_lock)
        {
            var expired = _sessions.Values.Where(s => now - s.UpdatedAt > ExpiryTtl).ToList();
            foreach (var session in expired)
            {
                // Issue #71: the TTL reap is logged with the two numbers that make it falsifiable -
                // the UpdatedAt it judged and the instant that stamp expired - so a TTL reap can
                // never be mistaken for an event-driven one in an incident timeline.
                _logger.LogInformation(
                    "Playback session {SessionId} expired (play session {PlaySessionId}, updated {UpdatedAt}, expired at {ExpiresAt}, sweep of {ExpiredCount}).",
                    session.Id,
                    session.PlaySessionId,
                    session.UpdatedAt,
                    session.UpdatedAt + ExpiryTtl,
                    expired.Count);
                RemoveNoLock(session.Id, PlaybackSessionRemovalReason.TtlSweep);
            }

            return expired.Count;
        }
    }

    /// <summary>
    /// #301: a play session id is the client's to choose, so a second user naming it plans a session
    /// of its own rather than taking over the first user's.
    /// </summary>
    private static bool BelongToDifferentUsers(PlaybackSessionRequest existing, PlaybackSessionRequest incoming)
        => !existing.Options.UserId.Equals(incoming.Options.UserId);

    private PlaybackSession StoreOrReplace(string? playSessionId, PlaybackSessionRequest request, PlaybackPlan plan, string? playbackAttemptId)
    {
        var now = _timeProvider.GetUtcNow();
        lock (_lock)
        {
            if (!string.IsNullOrEmpty(playSessionId)
                && _byPlaySessionId.TryGetValue(playSessionId, out var existingId)
                && _sessions.TryGetValue(existingId, out var existing)
                && !BelongToDifferentUsers(existing.Request, request))
            {
                // Issue #43: as in Patch, an attempt id the client did not resend is not forgotten.
                var updated = existing with
                {
                    Kind = request.Kind,
                    Request = request,
                    Plan = plan,
                    UpdatedAt = now,
                    PlaybackAttemptId = playbackAttemptId ?? existing.PlaybackAttemptId,
                };
                _sessions[existingId] = updated;

                _logger.LogInformation(
                    "Playback session {SessionId} replaced in place (play session {PlaySessionId}, method {OldPlayMethod} -> {NewPlayMethod}, kind {OldKind} -> {NewKind}, attempt {PlaybackAttemptId}).",
                    existingId,
                    playSessionId.ToSingleLogLine(),
                    existing.Plan.PlayMethod,
                    updated.Plan.PlayMethod,
                    existing.Kind,
                    updated.Kind,
                    updated.PlaybackAttemptId.ToSingleLogLine());

                return updated;
            }

            var session = new PlaybackSession(PlaybackSessionId.NewId(), request.Kind, playSessionId, request, plan, now, now, playbackAttemptId);
            _sessions[session.Id] = session;
            if (!string.IsNullOrEmpty(playSessionId))
            {
                _byPlaySessionId[playSessionId] = session.Id;
            }

            return session;
        }
    }

    /// <summary>
    /// The one place a session is removed, whatever the reason, so that every removal is logged with
    /// its reason and releases what the session held.
    /// </summary>
    /// <param name="id">The session to remove.</param>
    /// <param name="reason">Which actor is removing it.</param>
    /// <returns><c>true</c> when a session was actually removed.</returns>
    private bool RemoveNoLock(PlaybackSessionId id, PlaybackSessionRemovalReason reason)
    {
        if (!_sessions.Remove(id, out var session))
        {
            return false;
        }

        // The attempt id joins this line to the created and replaced ones; the reason says who ended
        // the session.
        // #203: id.Value.ToString("N") is PlaybackSessionId.ToString()'s own body projected at the
        // logging boundary - the same 32 hex characters, visible to the analysis.
        _logger.LogInformation(
            "Playback session {SessionId} removed (play session {PlaySessionId}, attempt {PlaybackAttemptId}, reason {RemovalReason}, created {CreatedAt}, updated {UpdatedAt}, age {AgeSeconds}s).",
            id.Value.ToString("N"),
            session.PlaySessionId.ToSingleLogLine(),
            session.PlaybackAttemptId.ToSingleLogLine(),
            reason,
            session.CreatedAt,
            session.UpdatedAt,
            (_timeProvider.GetUtcNow() - session.CreatedAt).TotalSeconds);

        // #301: another user's session can hold this id by now; its lifecycle state stays its own.
        if (!string.IsNullOrEmpty(session.PlaySessionId)
            && _byPlaySessionId.TryGetValue(session.PlaySessionId, out var mapped)
            && mapped.Equals(id))
        {
            _byPlaySessionId.Remove(session.PlaySessionId);
        }

        _v2PlanStore.Remove(id);

        // A Live TV session holds one reference on its tuner stream; every removal path releases it
        // (the close itself runs outside this lock).
        _liveStreams?.Release(id);

        return true;
    }

    /// <summary>
    /// #413: a revoked device's sessions end with its token, the way an explicit
    /// <c>DELETE /Playback/Sessions/{id}</c> ends one: the session and its retained plan are
    /// removed, then its owner's jobs under its play session are stopped and their output removed.
    /// Its capabilities were already revoked by device. Only sessions planned for that device and
    /// that user: a session of the same user on another device plays on.
    /// </summary>
    private void OnDeviceLoggedOut(object? sender, DeviceLoggedOutEventArgs e)
    {
        if (string.IsNullOrEmpty(e.DeviceId))
        {
            return;
        }

        List<PlaybackSession> ended;
        lock (_lock)
        {
            ended = _sessions.Values
                .Where(s => s.Request.Options.UserId.Equals(e.UserId)
                    && string.Equals(s.Request.Options.DeviceId, e.DeviceId, StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var session in ended)
            {
                RemoveNoLock(session.Id, PlaybackSessionRemovalReason.DeviceLoggedOut);
            }
        }

        foreach (var session in ended)
        {
            _logger.LogInformation(
                "Playback session {SessionId} ended: its device's token was revoked.",
                session.Id.Value.ToString("N"));
            if (!string.IsNullOrEmpty(session.PlaySessionId))
            {
                var owner = e.UserId;
                _ = StopJobsOfRevokedSessionAsync(session.PlaySessionId, owner);
            }
        }
    }

    private async Task StopJobsOfRevokedSessionAsync(string playSessionId, Guid owner)
    {
        try
        {
            await _transcodeManager.StopTranscodingJobs(playSessionId, job => owner.Equals(job.UserId)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Stopping the jobs of a revoked device's play session {PlaySessionId} failed.", playSessionId);
        }
    }

    private PlaybackPlan? Plan(PlaybackSessionRequest request) => request.Kind switch
    {
        PlaybackMediaKind.Audio => _planner.PlanAudio(request.Options),
        PlaybackMediaKind.Video => _planner.PlanVideo(request.Options),
        _ => throw new ArgumentOutOfRangeException(nameof(request), request.Kind, "Unknown playback media kind."),
    };
}
