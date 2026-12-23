using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Library;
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

    /// <summary>The token of the session's device was revoked (<see cref="IDeviceLoggedOutSource.DeviceLoggedOut"/>).</summary>
    DeviceLoggedOut,
}

/// <inheritdoc cref="IPlaybackSessionManager"/>
public sealed class PlaybackSessionManager : IPlaybackSessionManager, IDisposable
{
    // The end of a session whose client never deleted it: it crashed, or the browser was closed.
    // Generous on purpose: a paused film asks for nothing for hours.
    private static readonly TimeSpan ExpiryTtl = TimeSpan.FromHours(6);
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(30);

    private readonly ITranscodeManager _transcodeManager;
    private readonly IMediaSourceManager _mediaSourceManager;
    private readonly IDeviceLoggedOutSource _deviceLogouts;
    private readonly ILogger<PlaybackSessionManager> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly object _lock = new();
    private readonly Dictionary<PlaybackSessionId, PlaybackSession> _sessions = new();
    private readonly Timer _sweepTimer;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaybackSessionManager"/> class.
    /// </summary>
    /// <param name="transcodeManager">Stops the jobs of a session whose device lost its token.</param>
    /// <param name="mediaSourceManager">Closes the live stream a session opened, when the session ends.</param>
    /// <param name="deviceLogouts">Tells which devices lost their token; their sessions end with it.</param>
    /// <param name="logger">
    /// Receives one line per removal, with its <see cref="PlaybackSessionRemovalReason"/>, and one per
    /// replacement: what a session that disappears while it is played is diagnosed from.
    /// </param>
    /// <param name="timeProvider">
    /// The clock behind <c>CreatedAt</c>, <c>UpdatedAt</c> and the expiry; the system's when null.
    /// </param>
    public PlaybackSessionManager(
        ITranscodeManager transcodeManager,
        IMediaSourceManager mediaSourceManager,
        IDeviceLoggedOutSource deviceLogouts,
        ILogger<PlaybackSessionManager> logger,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(deviceLogouts);

        _transcodeManager = transcodeManager;
        _mediaSourceManager = mediaSourceManager;
        _deviceLogouts = deviceLogouts;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;

        _deviceLogouts.DeviceLoggedOut += OnDeviceLoggedOut;
        _sweepTimer = new Timer(_ => SweepExpired(_timeProvider.GetUtcNow()), null, SweepInterval, SweepInterval);
    }

    /// <inheritdoc/>
    public PlaybackSession Create(PlaybackSessionRequest request, PlaybackPlan plan, string? playSessionId = null, string? playbackAttemptId = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(plan);

        lock (_lock)
        {
            if (FindNoLock(request.UserId, playSessionId) is { } existing)
            {
                // This request opened a live stream of its own when it needed one, so the one the
                // session held is released even when both name the same stream: every open is one
                // more reader of the tuner.
                CloseLiveStream(existing);
                var replaced = ReplaceNoLock(existing, request, plan, playbackAttemptId);

                _logger.LogInformation(
                    "Playback session {SessionId} replaced in place (play session {PlaySessionId}, method {OldPlayMethod} -> {NewPlayMethod}, kind {OldKind} -> {NewKind}, attempt {PlaybackAttemptId}).",
                    existing.Id,
                    playSessionId.ToSingleLogLine(),
                    existing.Plan.Execution.Method,
                    replaced.Plan.Execution.Method,
                    existing.Request.Kind,
                    replaced.Request.Kind,
                    replaced.PlaybackAttemptId.ToSingleLogLine());

                return replaced;
            }

            var now = _timeProvider.GetUtcNow();
            var session = new PlaybackSession(PlaybackSessionId.NewId(), playSessionId, request, plan, now, now, playbackAttemptId);
            _sessions[session.Id] = session;
            return session;
        }
    }

    /// <inheritdoc/>
    public PlaybackSession? Replace(PlaybackSessionId id, PlaybackSessionRequest request, PlaybackPlan plan, string? playbackAttemptId = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(plan);

        lock (_lock)
        {
            if (!_sessions.TryGetValue(id, out var existing))
            {
                return null;
            }

            // The same item is usually planned on the live stream the session already holds. Another item
            // never is, even when both come from one tuner and the stream has the same id.
            if (!string.Equals(existing.Request.LiveStreamId, request.LiveStreamId, StringComparison.Ordinal)
                || !existing.Request.ItemId.Equals(request.ItemId))
            {
                CloseLiveStream(existing);
            }

            return ReplaceNoLock(existing, request, plan, playbackAttemptId);
        }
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
        _deviceLogouts.DeviceLoggedOut -= OnDeviceLoggedOut;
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
                // The two instants the expiry was judged on, so that this line proves itself.
                _logger.LogInformation(
                    "Playback session {SessionId} expired (play session {PlaySessionId}, updated {UpdatedAt}, expired at {ExpiresAt}, sweep of {ExpiredCount}).",
                    session.Id,
                    session.PlaySessionId.ToSingleLogLine(),
                    session.UpdatedAt,
                    session.UpdatedAt + ExpiryTtl,
                    expired.Count);
                RemoveNoLock(session.Id, PlaybackSessionRemovalReason.TtlSweep);
            }

            return expired.Count;
        }
    }

    /// <summary>
    /// Finds a user's session by its play session id. The client chooses that id, so another user naming
    /// the same one gets a session of its own.
    /// </summary>
    private PlaybackSession? FindNoLock(Guid userId, string? playSessionId)
        => string.IsNullOrEmpty(playSessionId)
            ? null
            : _sessions.Values.FirstOrDefault(session => session.Request.UserId.Equals(userId)
                && string.Equals(session.PlaySessionId, playSessionId, StringComparison.OrdinalIgnoreCase));

    private PlaybackSession ReplaceNoLock(PlaybackSession existing, PlaybackSessionRequest request, PlaybackPlan plan, string? playbackAttemptId)
    {
        var replaced = existing with
        {
            Request = request,
            Plan = plan,
            UpdatedAt = _timeProvider.GetUtcNow(),
            // An attempt id the client did not send again is not forgotten.
            PlaybackAttemptId = playbackAttemptId ?? existing.PlaybackAttemptId,
        };
        _sessions[existing.Id] = replaced;
        return replaced;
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
        // the session. Value.ToString("N") is the text of the id, spelled out for the log analysis.
        _logger.LogInformation(
            "Playback session {SessionId} removed (play session {PlaySessionId}, attempt {PlaybackAttemptId}, reason {RemovalReason}, created {CreatedAt}, updated {UpdatedAt}, age {AgeSeconds}s).",
            id.Value.ToString("N"),
            session.PlaySessionId.ToSingleLogLine(),
            session.PlaybackAttemptId.ToSingleLogLine(),
            reason,
            session.CreatedAt,
            session.UpdatedAt,
            (_timeProvider.GetUtcNow() - session.CreatedAt).TotalSeconds);

        CloseLiveStream(session);
        return true;
    }

    /// <summary>
    /// Releases the live stream a session opened, if any. In the background: sessions end under the
    /// lock, and a tuner can take its time to close.
    /// </summary>
    private void CloseLiveStream(PlaybackSession session)
    {
        if (session.Request.LiveStreamId is not { } liveStreamId)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await _mediaSourceManager.CloseLiveStream(liveStreamId).ConfigureAwait(false);
                _logger.LogInformation("Live stream {LiveStreamId} of playback session {SessionId} closed.", liveStreamId, session.Id.Value.ToString("N"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Closing live stream {LiveStreamId} of playback session {SessionId} failed.", liveStreamId, session.Id.Value.ToString("N"));
            }
        });
    }

    /// <summary>
    /// A revoked device's sessions end with its token, the way <c>DELETE /Playback/Sessions/{id}</c>
    /// ends one: the session is removed, then its owner's jobs under its play session are stopped and
    /// their output removed. Only the sessions of that user on that device: the same user plays on
    /// elsewhere.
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
                .Where(s => s.Request.UserId.Equals(e.UserId)
                    && string.Equals(s.Request.DeviceId, e.DeviceId, StringComparison.OrdinalIgnoreCase))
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
            _logger.LogError(ex, "Stopping the jobs of a revoked device's play session {PlaySessionId} failed.", playSessionId.ToSingleLogLine());
        }
    }
}
