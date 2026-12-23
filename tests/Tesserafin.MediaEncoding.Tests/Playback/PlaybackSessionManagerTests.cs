using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Moq;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Session;
using Tesserafin.MediaEncoding.Playback;
using Tesserafin.Model.Dlna;
using Tesserafin.Model.Session;
using Xunit;

namespace Tesserafin.MediaEncoding.Tests.Playback;

/// <summary>
/// What a playback session keeps, what replaces it, and what ends it: its client's delete, the
/// revocation of its device's token, or hours without use. Every clock is injected, so nothing here
/// waits for the sweep timer.
/// </summary>
public sealed class PlaybackSessionManagerTests : IDisposable
{
    private const string PlaySessionA = "play-session-a";
    private const string PlaySessionB = "play-session-b";
    private const string AttemptId = "attempt-1";

    private static readonly DateTimeOffset T0 = new(2026, 7, 20, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IPlaybackSessionPlanner> _planner = new();
    private readonly Mock<ITranscodeManager> _transcodes = new();
    private readonly Mock<ITranscodeOwnedStop> _stops;
    private readonly Mock<IDeviceLoggedOutSource> _devices = new();
    private readonly MutableTimeProvider _clock = new() { Now = T0 };
    private readonly RecordingLogger _logger = new();
    private readonly PlaybackSessionManager _manager;

    public PlaybackSessionManagerTests()
    {
        _stops = _transcodes.As<ITranscodeOwnedStop>();
        _stops
            .Setup(t => t.StopTranscodingJobs(It.IsAny<string>(), It.IsAny<Func<TranscodingJob, bool>>()))
            .Returns(Task.CompletedTask);
        _manager = new PlaybackSessionManager(_planner.Object, _transcodes.Object, _devices.Object, logger: _logger, timeProvider: _clock);
    }

    public void Dispose() => _manager.Dispose();

    [Fact]
    public void Create_ViablePlan_StoresTheRequestAndItsPlan()
    {
        var plan = new PlaybackPlan(PlayMethod.DirectPlay, default);
        var request = Request(plan);

        var session = _manager.Create(request, PlaySessionA);

        Assert.NotNull(session);
        Assert.Same(plan, session.Plan);
        Assert.Same(request, session.Request);
        Assert.Equal(PlaybackMediaKind.Video, session.Kind);
        Assert.Equal(PlaySessionA, session.PlaySessionId);
        Assert.Equal(T0, session.CreatedAt);
        Assert.Equal(session, _manager.Get(session.Id));
        Assert.Equal([session], _manager.GetAll());
    }

    [Fact]
    public void Create_NoViablePlan_ReturnsNullAndStoresNothing()
    {
        Assert.Null(_manager.Create(Request(null), PlaySessionA));

        Assert.Empty(_manager.GetAll());
    }

    [Fact]
    public void Create_AgainUnderTheSamePlaySession_ReplacesThePlanInPlace()
    {
        var first = Create(PlaySessionA);
        var plan = new PlaybackPlan(PlayMethod.Transcode, TranscodeReason.AudioCodecNotSupported);
        var request = Request(plan);

        var second = _manager.Create(request, PlaySessionA);

        Assert.NotNull(second);
        Assert.Equal(first.Id, second.Id);
        Assert.Same(plan, second.Plan);
        Assert.Same(request, second.Request);
        Assert.Equal([second], _manager.GetAll());
    }

    /// <summary>
    /// #301: a play session id is the client's to choose. Another user naming the same one gets a
    /// session of its own, and the first user's stays as it was.
    /// </summary>
    [Fact]
    public void Create_UnderAPlaySessionAnotherUserNamed_LeavesThatUsersSessionAlone()
    {
        var first = Create(PlaySessionA, userId: Guid.NewGuid());
        var second = Create(PlaySessionA, userId: Guid.NewGuid());

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(first, _manager.Get(first.Id));

        // The second user's session now holds the name; the end of the first does not take it away.
        Assert.True(_manager.Delete(first.Id));
        Assert.Equal(second.Id, Create(PlaySessionA, userId: second.Request.Options.UserId).Id);
    }

    [Fact]
    public void Patch_ExistingSession_ReplacesThePlanAndKeepsTheRest()
    {
        var session = Create(PlaySessionA, AttemptId);
        var plan = new PlaybackPlan(PlayMethod.Transcode, TranscodeReason.AudioCodecNotSupported);
        _clock.Now = T0.AddHours(1);

        var patched = _manager.Patch(session.Id, Request(plan));

        Assert.NotNull(patched);
        Assert.Equal(session.Id, patched.Id);
        Assert.Same(plan, patched.Plan);
        Assert.Equal(PlaySessionA, patched.PlaySessionId);
        Assert.Equal(AttemptId, patched.PlaybackAttemptId);
        Assert.Equal(T0, patched.CreatedAt);
        Assert.Equal(T0.AddHours(1), patched.UpdatedAt);
        Assert.Equal(patched, _manager.Get(session.Id));
    }

    [Fact]
    public void Patch_NoViablePlan_LeavesTheSessionAsItWas()
    {
        var session = Create(PlaySessionA);

        Assert.Null(_manager.Patch(session.Id, Request(null)));

        Assert.Equal(session, _manager.Get(session.Id));
    }

    [Fact]
    public void Patch_UnknownSession_ReturnsNull()
        => Assert.Null(_manager.Patch(PlaybackSessionId.NewId(), Request(new PlaybackPlan(PlayMethod.DirectPlay, default))));

    [Fact]
    public void Delete_ExistingSession_RemovesItOnce()
    {
        var session = Create(PlaySessionA);

        Assert.True(_manager.Delete(session.Id));

        Assert.Null(_manager.Get(session.Id));
        Assert.False(_manager.Delete(session.Id));
    }

    [Fact]
    public void SweepExpired_RemovesOnlyTheSessionsNothingUsedForSixHours()
    {
        var idle = Create(PlaySessionA);
        _clock.Now = T0.AddHours(5);
        var recent = Create(PlaySessionB);

        Assert.Equal(0, _manager.SweepExpired(T0.AddHours(6)));
        Assert.Equal(1, _manager.SweepExpired(T0.AddHours(6).AddSeconds(1)));

        Assert.Null(_manager.Get(idle.Id));
        Assert.NotNull(_manager.Get(recent.Id));
    }

    /// <summary>
    /// The session routes touch the session they serve: a long film must not lose its session while
    /// it is being read. That moves the stamp the sweep reads, and nothing else.
    /// </summary>
    [Fact]
    public void Touch_KeepsASessionInUseFromExpiring_AndChangesNothingElse()
    {
        var session = Create(PlaySessionA, AttemptId);
        _clock.Now = T0.AddHours(5);

        _manager.Touch(session.Id);

        Assert.Equal(0, _manager.SweepExpired(T0.AddHours(7)));
        Assert.Equal(session with { UpdatedAt = T0.AddHours(5) }, _manager.Get(session.Id));
    }

    [Fact]
    public void Touch_SessionThatIsGone_DoesNotBringItBack()
    {
        var session = Create(PlaySessionA);
        Assert.True(_manager.Delete(session.Id));

        _manager.Touch(session.Id);

        Assert.Empty(_manager.GetAll());
    }

    /// <summary>
    /// #413: revoking a device ends what that device plays: not another device of the same user, not
    /// another user on a device of the same name. Only its owner's jobs are stopped.
    /// </summary>
    [Fact]
    public void DeviceLoggedOut_EndsTheSessionsOfThatUserOnThatDevice()
    {
        var userId = Guid.NewGuid();
        var revoked = Create(PlaySessionA, userId: userId, deviceId: "phone");
        var otherDevice = Create(PlaySessionB, userId: userId, deviceId: "tv");
        var otherUser = Create("play-session-c", userId: Guid.NewGuid(), deviceId: "phone");

        _devices.Raise(d => d.DeviceLoggedOut += null, _devices.Object, new DeviceLoggedOutEventArgs("phone", userId));

        Assert.Null(_manager.Get(revoked.Id));
        Assert.NotNull(_manager.Get(otherDevice.Id));
        Assert.NotNull(_manager.Get(otherUser.Id));
        _stops.Verify(t => t.StopTranscodingJobs(PlaySessionA, It.IsAny<Func<TranscodingJob, bool>>()), Times.Once);
        _stops.VerifyNoOtherCalls();
    }

    /// <summary>
    /// Issue #71: the line a session that disappeared is diagnosed from says who removed it, which
    /// attempt it belonged to and how old it was.
    /// </summary>
    [Fact]
    public void Delete_LogsTheReasonTheAttemptAndTheAge()
    {
        var session = Create(PlaySessionA, AttemptId);
        _clock.Now = T0.AddMinutes(1);

        Assert.True(_manager.Delete(session.Id));

        var entry = Assert.Single(_logger.Entries);
        Assert.Contains("removed", entry.Message, StringComparison.Ordinal);
        // #203: projected at the logging boundary - the state dictionary carries the rendered
        // string; both shipped formatters write the same bytes (PlaybackSessionIdProjectionTests).
        Assert.Equal(session.Id.Value.ToString("N"), Assert.IsType<string>(entry.Properties["SessionId"]));
        Assert.Equal(PlaySessionA, entry.Properties["PlaySessionId"]);
        Assert.Equal(AttemptId, entry.Properties["PlaybackAttemptId"]);
        Assert.Equal(PlaybackSessionRemovalReason.HttpDelete, entry.Properties["RemovalReason"]);
        Assert.Equal(T0, entry.Properties["CreatedAt"]);
        Assert.Equal(T0, entry.Properties["UpdatedAt"]);
        Assert.Equal(60d, entry.Properties["AgeSeconds"]);
    }

    [Fact]
    public void SweepExpired_LogsWhatItJudgedAndTheReason()
    {
        Create(PlaySessionA);

        _manager.SweepExpired(T0.AddHours(7));

        var expiry = Assert.Single(_logger.Entries, e => e.Message.Contains("expired", StringComparison.Ordinal));
        Assert.Equal(T0, expiry.Properties["UpdatedAt"]);
        Assert.Equal(T0.AddHours(6), expiry.Properties["ExpiresAt"]);
        var removal = Assert.Single(_logger.Entries, e => e.Message.Contains("removed", StringComparison.Ordinal));
        Assert.Equal(PlaybackSessionRemovalReason.TtlSweep, removal.Properties["RemovalReason"]);
    }

    private PlaybackSession Create(string playSessionId, string? attemptId = null, Guid userId = default, string? deviceId = null)
    {
        var session = _manager.Create(Request(new PlaybackPlan(PlayMethod.DirectPlay, default), userId, deviceId), playSessionId, attemptId);
        Assert.NotNull(session);
        return session;
    }

    private PlaybackSessionRequest Request(PlaybackPlan? plan, Guid userId = default, string? deviceId = null)
    {
        var options = new MediaOptions { UserId = userId, DeviceId = deviceId };
        _planner.Setup(p => p.PlanVideo(options)).Returns(plan);
        return new PlaybackSessionRequest(PlaybackMediaKind.Video, options);
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class RecordingLogger : ILogger<PlaybackSessionManager>
    {
        public List<(string Message, Dictionary<string, object?> Properties)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var properties = state as IEnumerable<KeyValuePair<string, object?>> ?? [];
            Entries.Add((formatter(state, exception), properties.ToDictionary(p => p.Key, p => p.Value)));
        }
    }
}
