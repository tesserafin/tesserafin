using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.Events;
using Tesserafin.Controller.Events.Session;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Webhooks;
using Tesserafin.Data.Enums;
using Tesserafin.Extensions;

namespace Tesserafin.Server.Implementations.Webhooks;

/// <summary>
/// Tells the other applications when a viewer starts, pauses, resumes and stops.
/// </summary>
/// <param name="webhooks">The applications.</param>
public sealed class WebhookPlaybackEvents(IWebhookManager webhooks)
    : IEventConsumer<PlaybackStartEventArgs>, IEventConsumer<PlaybackProgressEventArgs>, IEventConsumer<PlaybackStopEventArgs>,
      IEventConsumer<SessionEndedEventArgs>
{
    private readonly Lock _gate = new();

    /// <summary>
    /// What each session that plays was last known to do. Players report where they are every few seconds, paused or not.
    /// </summary>
    private readonly Dictionary<string, State> _states = new(StringComparer.Ordinal);

    private enum State
    {
        Playing,
        Paused,

        /// <summary>
        /// The player lost its connection before it said that it stopped.
        /// </summary>
        Gone
    }

    /// <inheritdoc />
    public Task OnEvent(PlaybackStartEventArgs eventArgs)
    {
        Change(eventArgs.Session.Id, State.Playing);
        return SendAsync("playback.started", eventArgs);
    }

    /// <inheritdoc />
    public Task OnEvent(PlaybackProgressEventArgs eventArgs)
    {
        // The server repeats the last report by itself between two of them.
        if (eventArgs.IsAutomated)
        {
            return Task.CompletedTask;
        }

        var type = (Change(eventArgs.Session.Id, eventArgs.IsPaused ? State.Paused : State.Playing), eventArgs.IsPaused) switch
        {
            (State.Playing, true) => "playback.paused",
            (State.Paused, false) => "playback.resumed",

            // Its connection is back: it had never stopped.
            (State.Gone, false) => "playback.started",

            // Without what came before, as after a restart of the server, nothing says that this has just changed.
            _ => null
        };
        return type is null ? Task.CompletedTask : SendAsync(type, eventArgs);
    }

    /// <inheritdoc />
    public Task OnEvent(PlaybackStopEventArgs eventArgs)
        => Change(eventArgs.Session.Id, null) == State.Gone
            ? Task.CompletedTask
            : SendAsync("playback.stopped", eventArgs, eventArgs.PlayedToCompletion);

    /// <summary>
    /// A closed tab or a player that is switched off says nothing. Without this, the lights would stay down.
    /// </summary>
    /// <param name="eventArgs">The session that ends.</param>
    /// <returns>A task.</returns>
    public Task OnEvent(SessionEndedEventArgs eventArgs)
    {
        var session = eventArgs.Argument;

        // Without an item, it has just said that it stopped, and that message is on its way.
        var item = session.NowPlayingItem;
        lock (_gate)
        {
            if (item is null || !_states.TryGetValue(session.Id, out var state) || state == State.Gone)
            {
                return Task.CompletedTask;
            }

            _states[session.Id] = State.Gone;
        }

        return SendAsync("playback.stopped", new PlaybackStopEventArgs
        {
            Session = session,
            Item = session.FullNowPlayingItem,
            MediaInfo = item,
            DeviceId = session.DeviceId,
            DeviceName = session.DeviceName,
            ClientName = session.Client,
            PlaybackPositionTicks = session.PlayState?.PositionTicks
        });
    }

    private State? Change(string session, State? state)
    {
        lock (_gate)
        {
            State? before = _states.TryGetValue(session, out var known) ? known : null;
            if (state is null)
            {
                _states.Remove(session);
            }
            else if (before != State.Gone || state != State.Paused)
            {
                _states[session] = state.Value;
            }

            return before;
        }
    }

    private Task SendAsync(string type, PlaybackProgressEventArgs playback, bool? finished = null)
    {
        // The music of a page and the trailers are not what somebody sat down to watch.
        if (playback.Item is { IsThemeMedia: true } || playback.MediaInfo is not { } item)
        {
            return Task.CompletedTask;
        }

        var session = playback.Session;
        var isEpisode = item.Type == BaseItemKind.Episode;
        return webhooks.SendAsync(type, new
        {
            User = session.UserId.IsEmpty() ? null : new { Id = session.UserId, Name = session.UserName },
            Device = new { Id = playback.DeviceId, Name = playback.DeviceName, Application = playback.ClientName },
            Item = new WebhookItem(
                item.Id,
                item.Type.ToString(),
                item.Name,
                item.ProductionYear,
                item.SeriesName,
                isEpisode ? item.ParentIndexNumber : null,
                isEpisode ? item.IndexNumber : null,
                item.Album,
                item.RunTimeTicks / TimeSpan.TicksPerSecond),
            PositionSeconds = playback.PlaybackPositionTicks / TimeSpan.TicksPerSecond,
            Finished = finished
        });
    }
}
