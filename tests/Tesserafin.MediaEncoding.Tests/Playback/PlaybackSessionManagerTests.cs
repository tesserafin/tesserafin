using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Moq;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Session;
using Tesserafin.MediaEncoding.Playback;
using Xunit;

namespace Tesserafin.MediaEncoding.Tests.Playback;

/// <summary>
/// What a playback session keeps, what replaces it, and what ends it: its client's delete, the
/// revocation of its device's token, or hours without use. A session that opened a live stream closes it
/// exactly once, however it ends. Every clock is injected, so nothing here waits for the sweep timer.
/// </summary>
public sealed class PlaybackSessionManagerTests : IDisposable
{
    private const string PlaySessionA = "play-session-a";
    private const string PlaySessionB = "play-session-b";
    private const string AttemptId = "attempt-1";

    private static readonly DateTimeOffset T0 = new(2026, 7, 20, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<ITranscodeManager> _transcodes = new();
    private readonly Mock<ITranscodeOwnedStop> _stops;
    private readonly Mock<IMediaSourceManager> _mediaSources = new();
    private readonly ConcurrentQueue<string> _closedStreams = new();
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
        _mediaSources
            .Setup(m => m.CloseLiveStream(It.IsAny<string>()))
            .Callback<string>(_closedStreams.Enqueue)
            .Returns(Task.CompletedTask);
        _manager = new PlaybackSessionManager(_transcodes.Object, _mediaSources.Object, _devices.Object, _logger, _clock);
    }

    public void Dispose() => _manager.Dispose();

    [Fact]
    public void Create_StoresTheRequestAndItsPlan()
    {
        var request = SampleSessions.Request();

        var session = _manager.Create(request, SampleSessions.DirectPlay, PlaySessionA);

        Assert.Same(SampleSessions.DirectPlay, session.Plan);
        Assert.Same(request, session.Request);
        Assert.Equal(PlaySessionA, session.PlaySessionId);
        Assert.Equal(T0, session.CreatedAt);
        Assert.Equal(session, _manager.Get(session.Id));
        Assert.Equal([session], _manager.GetAll());
    }

    [Fact]
    public void Create_AgainUnderTheSamePlaySession_ReplacesThePlanInPlace()
    {
        var first = Create(PlaySessionA);
        var request = SampleSessions.Request();

        var second = _manager.Create(request, SampleSessions.Transcode, PlaySessionA);

        Assert.Equal(first.Id, second.Id);
        Assert.Same(SampleSessions.Transcode, second.Plan);
        Assert.Same(request, second.Request);
        Assert.Equal([second], _manager.GetAll());
    }

    /// <summary>
    /// A play session id is the client's to choose. Another user naming the same one gets a session of
    /// its own, and the first user's stays as it was.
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
        Assert.Equal(second.Id, Create(PlaySessionA, userId: second.Request.UserId).Id);
    }

    [Fact]
    public void Replace_ExistingSession_ReplacesThePlanAndKeepsTheRest()
    {
        var session = Create(PlaySessionA, AttemptId);
        _clock.Now = T0.AddHours(1);

        var replaced = _manager.Replace(session.Id, SampleSessions.Request(), SampleSessions.Transcode);

        Assert.NotNull(replaced);
        Assert.Equal(session.Id, replaced.Id);
        Assert.Same(SampleSessions.Transcode, replaced.Plan);
        Assert.Equal(PlaySessionA, replaced.PlaySessionId);
        Assert.Equal(AttemptId, replaced.PlaybackAttemptId);
        Assert.Equal(T0, replaced.CreatedAt);
        Assert.Equal(T0.AddHours(1), replaced.UpdatedAt);
        Assert.Equal(replaced, _manager.Get(session.Id));
    }

    [Fact]
    public void Replace_UnknownSession_ReturnsNull()
        => Assert.Null(_manager.Replace(PlaybackSessionId.NewId(), SampleSessions.Request(), SampleSessions.DirectPlay));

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
    /// Revoking a device ends what that device plays: not another device of the same user, not another
    /// user on a device of the same name. Only its owner's jobs are stopped.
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

    [Fact]
    public async Task Delete_ClosesTheLiveStreamTheSessionOpened()
    {
        var session = _manager.Create(SampleSessions.Request(liveStreamId: "live-1"), SampleSessions.Transcode, PlaySessionA);

        Assert.True(_manager.Delete(session.Id));
        Assert.False(_manager.Delete(session.Id));

        await AssertClosedAsync("live-1");
    }

    [Fact]
    public async Task SweepExpired_ClosesTheLiveStreamOfAnAbandonedSession()
    {
        _manager.Create(SampleSessions.Request(liveStreamId: "live-1"), SampleSessions.Transcode, PlaySessionA);

        Assert.Equal(1, _manager.SweepExpired(T0.AddDays(1)));

        await AssertClosedAsync("live-1");
    }

    // Every request that creates a session opens its own stream, and a tuner that is shared answers the
    // second with the first one's id. The session keeps one of the two, so the other is closed.
    [Theory]
    [InlineData("live-1")]
    [InlineData("live-2")]
    public async Task Create_AgainUnderTheSamePlaySession_ClosesTheStreamOfTheFirstRequest(string openedAgain)
    {
        _manager.Create(SampleSessions.Request(liveStreamId: "live-1"), SampleSessions.Transcode, PlaySessionA);

        var session = _manager.Create(SampleSessions.Request(liveStreamId: openedAgain), SampleSessions.Transcode, PlaySessionA);

        await AssertClosedAsync("live-1");
        Assert.True(_manager.Delete(session.Id));
        await AssertClosedAsync("live-1", openedAgain);
    }

    [Fact]
    public async Task Replace_ClosesTheHeldStreamOnlyWhenTheSessionStopsReadingIt()
    {
        var (channel, other) = (Guid.NewGuid(), Guid.NewGuid());
        var session = _manager.Create(SampleSessions.Request(itemId: channel, liveStreamId: "live-1"), SampleSessions.Transcode, PlaySessionA);

        // Another audio track of the channel: planned on the stream the session holds.
        _manager.Replace(session.Id, SampleSessions.Request(itemId: channel, liveStreamId: "live-1"), SampleSessions.Transcode);

        // Another stream, then another channel that a shared tuner answers with the same stream.
        _manager.Replace(session.Id, SampleSessions.Request(itemId: channel, liveStreamId: "live-2"), SampleSessions.Transcode);
        await AssertClosedAsync("live-1");
        _manager.Replace(session.Id, SampleSessions.Request(itemId: other, liveStreamId: "live-2"), SampleSessions.Transcode);
        await AssertClosedAsync("live-1", "live-2");

        // A film: nothing left to hold.
        _manager.Replace(session.Id, SampleSessions.Request(), SampleSessions.DirectPlay);
        await AssertClosedAsync("live-1", "live-2", "live-2");
        Assert.True(_manager.Delete(session.Id));
        await AssertClosedAsync("live-1", "live-2", "live-2");
    }

    /// <summary>
    /// The line a session that disappeared is diagnosed from says who removed it, which attempt it
    /// belonged to and how old it was.
    /// </summary>
    [Fact]
    public void Delete_LogsTheReasonTheAttemptAndTheAge()
    {
        var session = Create(PlaySessionA, AttemptId);
        _clock.Now = T0.AddMinutes(1);

        Assert.True(_manager.Delete(session.Id));

        var entry = Assert.Single(_logger.Entries);
        Assert.Contains("removed", entry.Message, StringComparison.Ordinal);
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
        => _manager.Create(SampleSessions.Request(userId, deviceId: deviceId), SampleSessions.DirectPlay, playSessionId, attemptId);

    /// <summary>
    /// Checks which streams were closed so far, in any order: they are closed in the background, so this
    /// waits for the expected number, then a little longer for one too many.
    /// </summary>
    private async Task AssertClosedAsync(params string[] expected)
    {
        for (var attempt = 0; attempt < 100 && _closedStreams.Count < expected.Length; attempt++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(expected.Order(StringComparer.Ordinal), _closedStreams.Order(StringComparer.Ordinal));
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
