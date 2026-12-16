using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Session;
using Tesserafin.Controller.Session.PlayOn;
using Tesserafin.Data;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Session;
using Tesserafin.Model.Session.PlayOn;

namespace Tesserafin.Server.Core.Session.PlayOn;

/// <summary>
/// In-memory Play on receiver registry (RFC-0009 §§3, 5.3, 5.4).
/// </summary>
/// <remarks>
/// Every decision that reads or changes a registration runs under that registration's lock: authorization,
/// the reference/revision/play-session comparison, the revision advance and the enqueue happen in one step,
/// so two controllers presenting the same revision cannot both be admitted. Admitted commands are forwarded
/// in order by one reader per registration, which rechecks authorization and the target before sending.
/// </remarks>
public sealed class PlayOnReceiverRegistry : IPlayOnReceiverRegistry, IAsyncDisposable
{
    /// <summary>
    /// How long an admitted start stays reserved without the receiver reporting playback.
    /// </summary>
    public static readonly TimeSpan StartReservation = TimeSpan.FromSeconds(30);

    private readonly ISessionManager _sessionManager;
    private readonly IUserManager _userManager;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PlayOnReceiverRegistry> _logger;
    private readonly ConcurrentDictionary<string, Registration> _byReference = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Registration> _bySession = new(StringComparer.Ordinal);
    private readonly Lock _registerGate = new();
    private readonly CancellationTokenSource _shutdown = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="PlayOnReceiverRegistry"/> class.
    /// </summary>
    /// <param name="sessionManager">The session manager.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="logger">The logger.</param>
    public PlayOnReceiverRegistry(
        ISessionManager sessionManager,
        IUserManager userManager,
        TimeProvider timeProvider,
        ILogger<PlayOnReceiverRegistry> logger)
    {
        _sessionManager = sessionManager;
        _userManager = userManager;
        _timeProvider = timeProvider;
        _logger = logger;

        _sessionManager.PlaybackStart += OnPlaybackStart;
        _sessionManager.PlaybackProgress += OnPlaybackProgress;
        _sessionManager.PlaybackStopped += OnPlaybackStopped;
        _sessionManager.SessionEnded += OnSessionEnded;
    }

    /// <inheritdoc />
    public PlayOnReceiverDto? Register(SessionInfo receiver)
    {
        ArgumentNullException.ThrowIfNull(receiver);

        if (receiver.UserId.Equals(Guid.Empty) || !receiver.SupportsMediaControl || !IsUserEnabled(receiver.UserId))
        {
            return null;
        }

        var registration = new Registration(NewReference(), receiver.Id, receiver.UserId);
        lock (_registerGate)
        {
            if (_bySession.TryGetValue(receiver.Id, out var previous))
            {
                Supersede(previous);
            }

            _bySession[receiver.Id] = registration;
            _byReference[registration.Reference] = registration;
        }

        registration.Reader = Task.Run(() => DeliverAsync(registration, _shutdown.Token));
        _logger.LogInformation("Play on receiver registered for session {SessionId}", receiver.Id);

        using (registration.Enter())
        {
            return ToDto(registration, receiver);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<PlayOnReceiverDto> GetReceivers(SessionInfo controller)
    {
        ArgumentNullException.ThrowIfNull(controller);

        var result = new List<PlayOnReceiverDto>();
        foreach (var registration in _byReference.Values)
        {
            using (registration.Enter())
            {
                if (registration.Superseded)
                {
                    continue;
                }

                var receiver = FindSession(registration.SessionId);
                if (receiver is null || !IsAuthorized(controller, registration, receiver))
                {
                    continue;
                }

                ExpireReservation(registration);
                result.Add(ToDto(registration, receiver));
            }
        }

        return result;
    }

    /// <inheritdoc />
    public PlayOnResult GetReceiver(SessionInfo controller, string reference)
    {
        ArgumentNullException.ThrowIfNull(controller);

        if (!_byReference.TryGetValue(reference, out var registration))
        {
            return new PlayOnResult(PlayOnOutcome.Unknown, null);
        }

        using (registration.Enter())
        {
            if (registration.Superseded)
            {
                return new PlayOnResult(PlayOnOutcome.Unknown, null);
            }

            var receiver = FindSession(registration.SessionId);
            if (receiver is null)
            {
                return new PlayOnResult(PlayOnOutcome.Unknown, null);
            }

            if (!IsAuthorized(controller, registration, receiver))
            {
                return new PlayOnResult(PlayOnOutcome.Refused, null);
            }

            ExpireReservation(registration);
            return new PlayOnResult(PlayOnOutcome.Admitted, ToDto(registration, receiver));
        }
    }

    /// <inheritdoc />
    public PlayOnResult TryAdmit(SessionInfo controller, string reference, PlayOnCommandRequest request)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(request);

        if (!_byReference.TryGetValue(reference, out var registration))
        {
            return new PlayOnResult(PlayOnOutcome.Unknown, null);
        }

        var command = request.Command;
        using (registration.Enter())
        {
            if (registration.Superseded)
            {
                return new PlayOnResult(PlayOnOutcome.Unknown, null);
            }

            var receiver = FindSession(registration.SessionId);
            if (receiver is null)
            {
                return new PlayOnResult(PlayOnOutcome.Unknown, null);
            }

            if (!IsAuthorized(controller, registration, receiver))
            {
                _logger.LogInformation(
                    "Play on command {Command} refused for controller session {ControllerSessionId}",
                    command?.Kind,
                    controller.Id);
                return new PlayOnResult(PlayOnOutcome.Refused, null);
            }

            ExpireReservation(registration);

            if (command is null || !IsWellFormed(command))
            {
                return new PlayOnResult(PlayOnOutcome.Invalid, ToDto(registration, receiver));
            }

            if (!IsDeclared(receiver, command.Kind))
            {
                return new PlayOnResult(PlayOnOutcome.Unsupported, ToDto(registration, receiver));
            }

            if (request.ExpectedRevision != registration.Revision || !TargetMatches(registration, command.Kind, request.ExpectedPlaySessionId))
            {
                return new PlayOnResult(PlayOnOutcome.Stale, ToDto(registration, receiver));
            }

            var admittedAt = _timeProvider.GetUtcNow();
            registration.Revision++;
            if (command.Kind == PlayOnCommandKind.Play)
            {
                registration.State = PlayOnReceiverState.Starting;
                registration.PlaySessionId = null;
                registration.ReservationDeadline = admittedAt + StartReservation;
            }

            registration.Queue.Writer.TryWrite(new AdmittedCommand(
                controller.Id,
                registration.Revision,
                registration.PlaySessionId,
                command));

            return new PlayOnResult(PlayOnOutcome.Admitted, ToDto(registration, receiver));
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _sessionManager.PlaybackStart -= OnPlaybackStart;
        _sessionManager.PlaybackProgress -= OnPlaybackProgress;
        _sessionManager.PlaybackStopped -= OnPlaybackStopped;
        _sessionManager.SessionEnded -= OnSessionEnded;

        await _shutdown.CancelAsync().ConfigureAwait(false);
        var readers = _byReference.Values.Select(r => r.Reader).OfType<Task>().ToArray();
        foreach (var registration in _byReference.Values)
        {
            registration.Queue.Writer.TryComplete();
        }

        try
        {
            await Task.WhenAll(readers).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }

        _shutdown.Dispose();
    }

    private static string NewReference()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static bool IsWellFormed(PlayOnCommand command)
        => command.Kind switch
        {
            PlayOnCommandKind.Play => command.ItemIds is { Count: > 0 } ids && !ids.Any(id => id.Equals(Guid.Empty)),
            PlayOnCommandKind.Seek => command.SeekPositionTicks is >= 0,
            PlayOnCommandKind.SetVolume => command.Volume is >= 0 and <= 100,
            PlayOnCommandKind.SetAudioStreamIndex or PlayOnCommandKind.SetSubtitleStreamIndex => command.StreamIndex is >= -1,
            PlayOnCommandKind.Pause or PlayOnCommandKind.Unpause or PlayOnCommandKind.Stop => true,
            _ => false,
        };

    private static bool IsDeclared(SessionInfo receiver, PlayOnCommandKind kind)
        => kind switch
        {
            PlayOnCommandKind.SetVolume => receiver.SupportedCommands.Contains(GeneralCommandType.SetVolume),
            PlayOnCommandKind.SetAudioStreamIndex => receiver.SupportedCommands.Contains(GeneralCommandType.SetAudioStreamIndex),
            PlayOnCommandKind.SetSubtitleStreamIndex => receiver.SupportedCommands.Contains(GeneralCommandType.SetSubtitleStreamIndex),
            _ => receiver.SupportsMediaControl,
        };

    private static bool TargetMatches(Registration registration, PlayOnCommandKind kind, string? expectedPlaySessionId)
        => kind == PlayOnCommandKind.Play
            ? registration.State == PlayOnReceiverState.Idle && string.IsNullOrEmpty(expectedPlaySessionId)
            : registration.State == PlayOnReceiverState.Active
                && string.Equals(registration.PlaySessionId, expectedPlaySessionId, StringComparison.Ordinal);

    private static PlayOnReceiverDto ToDto(Registration registration, SessionInfo? receiver)
        => new()
        {
            Reference = registration.Reference,
            Revision = registration.Revision,
            State = registration.State,
            PlaySessionId = registration.State == PlayOnReceiverState.Active ? registration.PlaySessionId : null,
            DeviceName = receiver?.DeviceName,
            Client = receiver?.Client,
        };

    private void Supersede(Registration registration)
    {
        using (registration.Enter())
        {
            registration.Superseded = true;
        }

        _byReference.TryRemove(registration.Reference, out _);
        _bySession.TryRemove(new KeyValuePair<string, Registration>(registration.SessionId, registration));
        registration.Queue.Writer.TryComplete();
    }

    private SessionInfo? FindSession(string sessionId)
        => _sessionManager.Sessions.FirstOrDefault(s => string.Equals(s.Id, sessionId, StringComparison.Ordinal));

    private bool IsUserEnabled(Guid userId)
    {
        var user = _userManager.GetUserById(userId);
        return user is not null && !user.HasPermission(PermissionKind.IsDisabled);
    }

    /// <summary>
    /// RFC-0009 §5.3 for P1: the controller and the receiver belong to the same enabled user, the controller
    /// session is still live, and the receiver still accepts media control. Evaluated with the rights in force now.
    /// </summary>
    private bool IsAuthorized(SessionInfo controller, Registration registration, SessionInfo receiver)
        => !controller.UserId.Equals(Guid.Empty)
            && controller.UserId.Equals(registration.UserId)
            && receiver.UserId.Equals(registration.UserId)
            && FindSession(controller.Id) is not null
            && receiver.SupportsMediaControl
            && IsUserEnabled(registration.UserId);

    private void ExpireReservation(Registration registration)
    {
        if (registration.State == PlayOnReceiverState.Starting
            && registration.ReservationDeadline <= _timeProvider.GetUtcNow())
        {
            ReleaseReservation(registration);
        }
    }

    private void ReleaseReservation(Registration registration)
    {
        registration.State = PlayOnReceiverState.Idle;
        registration.ReservationDeadline = null;
        registration.PlaySessionId = null;
        registration.Revision++;
    }

    private static void RememberEnded(Registration registration, string playSessionId)
    {
        if (registration.EndedPlaySessions.Count >= 16)
        {
            registration.EndedPlaySessions.Clear();
        }

        registration.EndedPlaySessions.Add(playSessionId);
    }

    private void OnPlaybackStart(object? sender, PlaybackProgressEventArgs e)
        => ObservePlayback(e, stopped: false);

    private void OnPlaybackProgress(object? sender, PlaybackProgressEventArgs e)
        => ObservePlayback(e, stopped: false);

    private void OnPlaybackStopped(object? sender, PlaybackStopEventArgs e)
        => ObservePlayback(e, stopped: true);

    /// <summary>
    /// Applies a receiver-reported playback change. Start and stop events are queued by the session manager
    /// and may arrive after later progress reports, so each transition is idempotent and matched on the
    /// play session it names.
    /// </summary>
    private void ObservePlayback(PlaybackProgressEventArgs e, bool stopped)
    {
        if (e.Session is null
            || string.IsNullOrEmpty(e.PlaySessionId)
            || !_bySession.TryGetValue(e.Session.Id, out var registration))
        {
            return;
        }

        var playState = e.Session.PlayState;
        using (registration.Enter())
        {
            if (registration.Superseded)
            {
                return;
            }

            ExpireReservation(registration);
            var samePlaySession = registration.State == PlayOnReceiverState.Active
                && string.Equals(registration.PlaySessionId, e.PlaySessionId, StringComparison.Ordinal);

            if (stopped)
            {
                RememberEnded(registration, e.PlaySessionId);
                if (samePlaySession)
                {
                    registration.State = PlayOnReceiverState.Idle;
                    registration.PlaySessionId = null;
                    registration.Revision++;
                }

                return;
            }

            if (!samePlaySession)
            {
                if (registration.EndedPlaySessions.Contains(e.PlaySessionId))
                {
                    return;
                }

                registration.State = PlayOnReceiverState.Active;
                registration.PlaySessionId = e.PlaySessionId;
                registration.ReservationDeadline = null;
                registration.IsPaused = e.IsPaused;
                registration.AudioStreamIndex = playState?.AudioStreamIndex;
                registration.SubtitleStreamIndex = playState?.SubtitleStreamIndex;
                registration.Revision++;
                return;
            }

            if (registration.IsPaused != e.IsPaused
                || registration.AudioStreamIndex != playState?.AudioStreamIndex
                || registration.SubtitleStreamIndex != playState?.SubtitleStreamIndex)
            {
                registration.IsPaused = e.IsPaused;
                registration.AudioStreamIndex = playState?.AudioStreamIndex;
                registration.SubtitleStreamIndex = playState?.SubtitleStreamIndex;
                registration.Revision++;
            }
        }
    }

    private void OnSessionEnded(object? sender, SessionEventArgs e)
    {
        if (e.SessionInfo is null || !_bySession.TryGetValue(e.SessionInfo.Id, out var registration))
        {
            return;
        }

        lock (_registerGate)
        {
            Supersede(registration);
        }
    }

    private async Task DeliverAsync(Registration registration, CancellationToken cancellationToken)
    {
        await foreach (var admitted in registration.Queue.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            SessionInfo? receiver;
            using (registration.Enter())
            {
                receiver = FindSession(registration.SessionId);
                var controller = FindSession(admitted.ControllerSessionId);
                if (registration.Superseded
                    || receiver is null
                    || controller is null
                    || !IsAuthorized(controller, registration, receiver)
                    || !StillTargeted(registration, admitted))
                {
                    _logger.LogInformation(
                        "Play on command {Command} at revision {Revision} dropped before delivery: the receiver or its play session changed",
                        admitted.Command.Kind,
                        admitted.Revision);
                    continue;
                }
            }

            try
            {
                await SendAsync(registration, receiver, admitted, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Play on command {Command} could not be delivered", admitted.Command.Kind);
                if (admitted.Command.Kind == PlayOnCommandKind.Play)
                {
                    using (registration.Enter())
                    {
                        if (registration.State == PlayOnReceiverState.Starting)
                        {
                            ReleaseReservation(registration);
                        }
                    }
                }
            }
        }
    }

    private bool StillTargeted(Registration registration, AdmittedCommand admitted)
    {
        ExpireReservation(registration);
        return admitted.Command.Kind == PlayOnCommandKind.Play
            ? registration.State == PlayOnReceiverState.Starting
            : registration.State == PlayOnReceiverState.Active
                && string.Equals(registration.PlaySessionId, admitted.PlaySessionId, StringComparison.Ordinal);
    }

    private Task SendAsync(Registration registration, SessionInfo receiver, AdmittedCommand admitted, CancellationToken cancellationToken)
    {
        var command = admitted.Command;

        // The controller and the receiver both belong to the registration's user (IsAuthorized).
        var caller = new SessionCaller(registration.UserId, IsApiKey: false);
        switch (command.Kind)
        {
            case PlayOnCommandKind.Play:
                return _sessionManager.SendPlayCommand(
                    caller,
                    receiver.Id,
                    new PlayRequest
                    {
                        ItemIds = command.ItemIds!.ToArray(),
                        StartPositionTicks = command.StartPositionTicks,
                        PlayCommand = PlayCommand.PlayNow,
                        ControllingUserId = registration.UserId,
                    },
                    cancellationToken);
            case PlayOnCommandKind.Pause:
            case PlayOnCommandKind.Unpause:
            case PlayOnCommandKind.Seek:
            case PlayOnCommandKind.Stop:
                return _sessionManager.SendPlaystateCommand(
                    caller,
                    receiver.Id,
                    new PlaystateRequest
                    {
                        Command = command.Kind switch
                        {
                            PlayOnCommandKind.Pause => PlaystateCommand.Pause,
                            PlayOnCommandKind.Unpause => PlaystateCommand.Unpause,
                            PlayOnCommandKind.Seek => PlaystateCommand.Seek,
                            _ => PlaystateCommand.Stop,
                        },
                        SeekPositionTicks = command.SeekPositionTicks,
                    },
                    cancellationToken);
            default:
                var general = new GeneralCommand
                {
                    Name = command.Kind switch
                    {
                        PlayOnCommandKind.SetVolume => GeneralCommandType.SetVolume,
                        PlayOnCommandKind.SetAudioStreamIndex => GeneralCommandType.SetAudioStreamIndex,
                        _ => GeneralCommandType.SetSubtitleStreamIndex,
                    },
                    ControllingUserId = registration.UserId,
                };
                general.Arguments[command.Kind == PlayOnCommandKind.SetVolume ? "Volume" : "Index"] =
                    (command.Kind == PlayOnCommandKind.SetVolume ? command.Volume!.Value : command.StreamIndex!.Value)
                        .ToString(CultureInfo.InvariantCulture);
                return _sessionManager.SendGeneralCommand(caller, receiver.Id, general, cancellationToken);
        }
    }

    private sealed record AdmittedCommand(string ControllerSessionId, long Revision, string? PlaySessionId, PlayOnCommand Command);

    private sealed class Registration
    {
        private readonly Lock _gate = new();

        public Registration(string reference, string sessionId, Guid userId)
        {
            Reference = reference;
            SessionId = sessionId;
            UserId = userId;
        }

        public string Reference { get; }

        public string SessionId { get; }

        public Guid UserId { get; }

        public Channel<AdmittedCommand> Queue { get; } = Channel.CreateUnbounded<AdmittedCommand>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

        public Task? Reader { get; set; }

        public bool Superseded { get; set; }

        public long Revision { get; set; }

        public PlayOnReceiverState State { get; set; }

        public string? PlaySessionId { get; set; }

        public DateTimeOffset? ReservationDeadline { get; set; }

        public bool IsPaused { get; set; }

        public int? AudioStreamIndex { get; set; }

        public int? SubtitleStreamIndex { get; set; }

        public HashSet<string> EndedPlaySessions { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Enters the registration's lock. Every read or change of the registration's state runs inside it.
        /// </summary>
        /// <returns>The lock scope to dispose.</returns>
        public Lock.Scope Enter() => _gate.EnterScope();
    }
}
