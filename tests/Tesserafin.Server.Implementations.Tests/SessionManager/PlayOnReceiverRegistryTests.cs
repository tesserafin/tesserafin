using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Session;
using Tesserafin.Controller.Session.PlayOn;
using Tesserafin.Data;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Session;
using Tesserafin.Model.Session.PlayOn;
using Tesserafin.Server.Core.Session.PlayOn;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.SessionManager;

/// <summary>
/// RFC-0009 §5.4 / §10.3: the stale-command guard is atomic and scoped to one receiver registration.
/// </summary>
public sealed class PlayOnReceiverRegistryTests : IAsyncDisposable
{
    private readonly Mock<ISessionManager> _sessionManager = new();
    private readonly Mock<IUserManager> _userManager = new();
    private readonly ManualTime _time;
    private readonly List<SessionInfo> _sessions = [];
    private readonly ConcurrentQueue<(string Target, object Command)> _sent = new();
    private readonly User _alice;
    private readonly User _bob;
#pragma warning disable CA2213 // Disposed through _sessions in DisposeAsync; the analyzer only sees direct field disposal.
    private readonly SessionInfo _receiver;
    private readonly SessionInfo _phone;
    private readonly SessionInfo _tablet;
    private readonly SessionInfo _bobPhone;
#pragma warning restore CA2213
    private readonly PlayOnReceiverRegistry _registry;

    /// <summary>
    /// While a race runs, every clock read inside the admission step waits here for the other controller.
    /// The admission reads the clock after comparing the revision and before advancing it. Without the
    /// registration lock both admissions meet there, both having passed the comparison; with the lock the
    /// first waits out the short timeout alone. This makes the race deterministic instead of timing-dependent.
    /// </summary>
#pragma warning disable CA2213 // Borrowed: the race test owns the barrier in a using and clears this field.
    private Barrier? _rendezvous;
#pragma warning restore CA2213

    public PlayOnReceiverRegistryTests()
    {
        _time = new ManualTime(() => _rendezvous);
        _alice = new User("alice", "auth", "reset") { Id = Guid.NewGuid() };
        _bob = new User("bob", "auth", "reset") { Id = Guid.NewGuid() };
        _userManager.Setup(m => m.GetUserById(_alice.Id)).Returns(() => _alice);
        _userManager.Setup(m => m.GetUserById(_bob.Id)).Returns(() => _bob);

        _receiver = NewSession("tv", _alice.Id, controllable: true);
        _phone = NewSession("phone", _alice.Id, controllable: false);
        _tablet = NewSession("tablet", _alice.Id, controllable: false);
        _bobPhone = NewSession("bob-phone", _bob.Id, controllable: false);

        _sessionManager.SetupGet(m => m.Sessions).Returns(() => _sessions.ToArray());
        _sessionManager
            .Setup(m => m.SendPlayCommand(It.IsAny<SessionCaller>(), It.IsAny<string>(), It.IsAny<PlayRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SessionCaller, string, PlayRequest, CancellationToken>((_, target, command, _) => _sent.Enqueue((target, command)))
            .Returns(Task.CompletedTask);
        _sessionManager
            .Setup(m => m.SendPlaystateCommand(It.IsAny<SessionCaller>(), It.IsAny<string>(), It.IsAny<PlaystateRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SessionCaller, string, PlaystateRequest, CancellationToken>((_, target, command, _) => _sent.Enqueue((target, command)))
            .Returns(Task.CompletedTask);

        _registry = new PlayOnReceiverRegistry(_sessionManager.Object, _userManager.Object, _time, NullLogger<PlayOnReceiverRegistry>.Instance);
    }

    public async ValueTask DisposeAsync()
    {
        await _registry.DisposeAsync();

        // _receiver, _phone, _tablet and _bobPhone are in _sessions with every other session.
        foreach (var session in _sessions)
        {
            await session.DisposeAsync();
        }
    }

    [Fact]
    public void Register_AssignsAnOpaqueReferenceAtRevisionZero()
    {
        var registration = Register();

        Assert.Equal(PlayOnReceiverState.Idle, registration.State);
        Assert.Equal(0, registration.Revision);
        Assert.True(registration.Reference.Length >= 43, "256 bits, base64url");
        Assert.Null(_registry.Register(_phone));
    }

    [Fact]
    public async Task TwoControllersRacingToStartFromIdle_AdmitExactlyOne()
    {
        for (var round = 0; round < 20; round++)
        {
            var registration = Register();
            var outcomes = await RaceAsync(registration.Reference, Play(registration.Revision), Play(registration.Revision));

            Assert.Equal(1, outcomes.Count(o => o == PlayOnOutcome.Admitted));
            Assert.Equal(1, outcomes.Count(o => o == PlayOnOutcome.Stale));
        }
    }

    [Fact]
    public async Task TwoControllersRacingOnOnePlaySession_AdmitExactlyOne()
    {
        for (var round = 0; round < 20; round++)
        {
            var registration = Register();
            var active = Start(registration, "ps-" + round);

            var outcomes = await RaceAsync(
                registration.Reference,
                Command(PlayOnCommandKind.Pause, active.Revision, active.PlaySessionId),
                Command(PlayOnCommandKind.Pause, active.Revision, active.PlaySessionId));

            Assert.Equal(1, outcomes.Count(o => o == PlayOnOutcome.Admitted));
            Assert.Equal(1, outcomes.Count(o => o == PlayOnOutcome.Stale));
        }
    }

    [Fact]
    public void FreshRegistration_RejectsItsPredecessor_EvenWithReusedRevisionAndPlaySession()
    {
        var old = Register();
        var oldActive = Start(old, "ps-reused");

        var fresh = Register();
        var freshActive = Start(fresh, "ps-reused");
        Assert.Equal(oldActive.Revision, freshActive.Revision);
        Assert.NotEqual(old.Reference, fresh.Reference);

        var stale = _registry.TryAdmit(_phone, old.Reference, Command(PlayOnCommandKind.Pause, oldActive.Revision, "ps-reused"));
        Assert.Equal(PlayOnOutcome.Unknown, stale.Outcome);
        Assert.Equal(PlayOnOutcome.Unknown, _registry.GetReceiver(_phone, old.Reference).Outcome);

        var current = _registry.TryAdmit(_phone, fresh.Reference, Command(PlayOnCommandKind.Pause, freshActive.Revision, "ps-reused"));
        Assert.Equal(PlayOnOutcome.Admitted, current.Outcome);
    }

    [Fact]
    public void CrossUserCommand_IsRefusedWithoutEffect()
    {
        var registration = Register();
        var active = Start(registration, "ps-1");

        var refused = _registry.TryAdmit(_bobPhone, registration.Reference, Command(PlayOnCommandKind.Stop, active.Revision, "ps-1"));

        Assert.Equal(PlayOnOutcome.Refused, refused.Outcome);
        Assert.Null(refused.Receiver);
        var after = Read(registration.Reference);
        Assert.Equal(active.Revision, after.Revision);
        Assert.Equal(PlayOnReceiverState.Active, after.State);
        Assert.DoesNotContain(_bobPhone.Id, _registry.GetReceivers(_bobPhone).Select(r => r.Reference));
        Assert.Empty(_registry.GetReceivers(_bobPhone));
    }

    [Fact]
    public void CommandAfterTheUserIsDisabled_IsJudgedByTheNewRights()
    {
        var registration = Register();
        _alice.SetPermission(PermissionKind.IsDisabled, true);

        Assert.Equal(PlayOnOutcome.Refused, _registry.TryAdmit(_phone, registration.Reference, Play(registration.Revision)).Outcome);
        Assert.Equal(0, ReadUnchecked(registration.Reference));
    }

    [Fact]
    public void StartReservation_ExpiresBackToIdle()
    {
        var registration = Register();
        var admitted = _registry.TryAdmit(_phone, registration.Reference, Play(registration.Revision));
        Assert.Equal(PlayOnReceiverState.Starting, admitted.Receiver!.State);

        Assert.Equal(PlayOnOutcome.Stale, _registry.TryAdmit(_tablet, registration.Reference, Play(admitted.Receiver.Revision)).Outcome);

        _time.Advance(PlayOnReceiverRegistry.StartReservation);
        var after = Read(registration.Reference);
        Assert.Equal(PlayOnReceiverState.Idle, after.State);
        Assert.True(after.Revision > admitted.Receiver.Revision);
        Assert.Equal(PlayOnOutcome.Admitted, _registry.TryAdmit(_tablet, registration.Reference, Play(after.Revision)).Outcome);
    }

    [Fact]
    public void ProgressTicks_KeepTheRevision_StateChangesAdvanceIt()
    {
        var registration = Register();
        var active = Start(registration, "ps-1");

        Report(_receiver, "ps-1", isPaused: false, positionTicks: 10);
        Report(_receiver, "ps-1", isPaused: false, positionTicks: 20);
        Assert.Equal(active.Revision, Read(registration.Reference).Revision);

        Report(_receiver, "ps-1", isPaused: true, positionTicks: 20);
        Assert.Equal(active.Revision + 1, Read(registration.Reference).Revision);

        _receiver.PlayState.AudioStreamIndex = 2;
        Report(_receiver, "ps-1", isPaused: true, positionTicks: 20);
        Assert.Equal(active.Revision + 2, Read(registration.Reference).Revision);
    }

    [Fact]
    public void LateStartAfterStop_DoesNotRevivePlaySession()
    {
        var registration = Register();
        Start(registration, "ps-1");
        Stop(_receiver, "ps-1");
        var idle = Read(registration.Reference);

        _sessionManager.Raise(m => m.PlaybackStart += null, new PlaybackProgressEventArgs { Session = _receiver, PlaySessionId = "ps-1" });

        var after = Read(registration.Reference);
        Assert.Equal(PlayOnReceiverState.Idle, after.State);
        Assert.Equal(idle.Revision, after.Revision);
    }

    [Fact]
    public async Task AdmittedCommands_AreDeliveredInOrder_AndDroppedWhenTheRegistrationIsReplaced()
    {
        var registration = Register();
        var active = Start(registration, "ps-1");
        var pause = _registry.TryAdmit(_phone, registration.Reference, Command(PlayOnCommandKind.Pause, active.Revision, "ps-1"));
        var seek = _registry.TryAdmit(_phone, registration.Reference, Command(PlayOnCommandKind.Seek, pause.Receiver!.Revision, "ps-1", seek: 42));
        Assert.Equal(PlayOnOutcome.Admitted, seek.Outcome);

        await WaitUntilAsync(() => _sent.Count == 2);
        var delivered = _sent.Select(s => ((PlaystateRequest)s.Command).Command).ToArray();
        Assert.Equal([PlaystateCommand.Pause, PlaystateCommand.Seek], delivered);

        // Superseding the registration completes its queue: an admitted command not yet delivered must not reach the receiver.
        var blocked = new TaskCompletionSource();
        _sessionManager
            .Setup(m => m.SendPlaystateCommand(It.IsAny<SessionCaller>(), It.IsAny<string>(), It.IsAny<PlaystateRequest>(), It.IsAny<CancellationToken>()))
            .Returns(() => blocked.Task);
        var current = Read(registration.Reference);
        _registry.TryAdmit(_phone, registration.Reference, Command(PlayOnCommandKind.Unpause, current.Revision, "ps-1"));
        _registry.TryAdmit(_phone, registration.Reference, Command(PlayOnCommandKind.Stop, current.Revision + 1, "ps-1"));
        Register();
        blocked.SetResult();
        await Task.Delay(100, TestContext.Current.CancellationToken);

        _sessionManager.Verify(
            m => m.SendPlaystateCommand(It.IsAny<SessionCaller>(), It.IsAny<string>(), It.Is<PlaystateRequest>(r => r.Command == PlaystateCommand.Stop), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public void UndeclaredOrMalformedCommands_AreNotAdmitted()
    {
        var registration = Register();
        var active = Start(registration, "ps-1");

        Assert.Equal(PlayOnOutcome.Unsupported, _registry.TryAdmit(_phone, registration.Reference, Command(PlayOnCommandKind.SetVolume, active.Revision, "ps-1", volume: 10)).Outcome);
        Assert.Equal(PlayOnOutcome.Invalid, _registry.TryAdmit(_phone, registration.Reference, Command(PlayOnCommandKind.Seek, active.Revision, "ps-1")).Outcome);
        Assert.Equal(active.Revision, Read(registration.Reference).Revision);
    }

    [Fact]
    public void ReceiverWhoseSessionIsGone_IsUnknownNotRefused()
    {
        var registration = Register();
        _sessions.Remove(_receiver);

        Assert.Equal(PlayOnOutcome.Unknown, _registry.TryAdmit(_phone, registration.Reference, Play(registration.Revision)).Outcome);
        Assert.Equal(PlayOnOutcome.Unknown, _registry.GetReceiver(_phone, registration.Reference).Outcome);
        Assert.Empty(_registry.GetReceivers(_phone));
    }

    private static PlayOnCommandRequest Play(long revision)
        => new() { ExpectedRevision = revision, Command = new PlayOnCommand { Kind = PlayOnCommandKind.Play, ItemIds = [Guid.NewGuid()] } };

    private static PlayOnCommandRequest Command(PlayOnCommandKind kind, long revision, string? playSessionId, long? seek = null, int? volume = null)
        => new()
        {
            ExpectedRevision = revision,
            ExpectedPlaySessionId = playSessionId,
            Command = new PlayOnCommand { Kind = kind, SeekPositionTicks = seek, Volume = volume },
        };

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(condition());
    }

    private SessionInfo NewSession(string id, Guid userId, bool controllable)
    {
        var controller = new Mock<ISessionController>();
        controller.SetupGet(c => c.IsSessionActive).Returns(true);
        controller.SetupGet(c => c.SupportsMediaControl).Returns(true);
        var session = new SessionInfo(_sessionManager.Object, NullLogger.Instance)
        {
            Id = id,
            UserId = userId,
            DeviceName = id,
            Client = "test",
            Capabilities = new ClientCapabilities { SupportsMediaControl = controllable },
        };
        session.AddController(controller.Object);
        _sessions.Add(session);
        return session;
    }

    private PlayOnReceiverDto Register() => _registry.Register(_receiver)!;

    private PlayOnReceiverDto Read(string reference)
    {
        var result = _registry.GetReceiver(_phone, reference);
        Assert.Equal(PlayOnOutcome.Admitted, result.Outcome);
        return result.Receiver!;
    }

    private long ReadUnchecked(string reference)
    {
        _alice.SetPermission(PermissionKind.IsDisabled, false);
        try
        {
            return Read(reference).Revision;
        }
        finally
        {
            _alice.SetPermission(PermissionKind.IsDisabled, true);
        }
    }

    private PlayOnReceiverDto Start(PlayOnReceiverDto registration, string playSessionId)
    {
        _sessionManager.Raise(m => m.PlaybackStart += null, new PlaybackProgressEventArgs { Session = _receiver, PlaySessionId = playSessionId });
        var active = Read(registration.Reference);
        Assert.Equal(PlayOnReceiverState.Active, active.State);
        Assert.Equal(playSessionId, active.PlaySessionId);
        return active;
    }

    private void Report(SessionInfo session, string playSessionId, bool isPaused, long positionTicks)
        => _sessionManager.Raise(
            m => m.PlaybackProgress += null,
            new PlaybackProgressEventArgs { Session = session, PlaySessionId = playSessionId, IsPaused = isPaused, PlaybackPositionTicks = positionTicks });

    private void Stop(SessionInfo session, string playSessionId)
        => _sessionManager.Raise(m => m.PlaybackStopped += null, new PlaybackStopEventArgs { Session = session, PlaySessionId = playSessionId });

    private async Task<PlayOnOutcome[]> RaceAsync(string reference, PlayOnCommandRequest first, PlayOnCommandRequest second)
    {
        using var barrier = new Barrier(2);
        using var rendezvous = new Barrier(2);
        _rendezvous = rendezvous;
        var a = Task.Run(() =>
        {
            barrier.SignalAndWait();
            return _registry.TryAdmit(_phone, reference, first).Outcome;
        });
        var b = Task.Run(() =>
        {
            barrier.SignalAndWait();
            return _registry.TryAdmit(_tablet, reference, second).Outcome;
        });
        try
        {
            return await Task.WhenAll(a, b);
        }
        finally
        {
            _rendezvous = null;
        }
    }

    private sealed class ManualTime(Func<Barrier?> rendezvous) : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow()
        {
            rendezvous()?.SignalAndWait(TimeSpan.FromMilliseconds(50));
            return _now;
        }

        public void Advance(TimeSpan by) => _now += by;
    }
}
