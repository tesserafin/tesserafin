using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;
using Tesserafin.Controller.Events;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Webhooks;
using Tesserafin.Data.Enums;

namespace Tesserafin.Server.Implementations.Webhooks;

/// <summary>
/// Tells the other applications when a viewer starts, pauses, resumes and stops.
/// </summary>
/// <param name="webhooks">The applications.</param>
public sealed class WebhookPlaybackEvents(IWebhookManager webhooks)
    : IEventConsumer<PlaybackStartEventArgs>, IEventConsumer<PlaybackProgressEventArgs>, IEventConsumer<PlaybackStopEventArgs>
{
    /// <summary>
    /// Whether each session that plays is paused. Players report where they are every few seconds, paused or not.
    /// </summary>
    private readonly ConcurrentDictionary<string, bool> _paused = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task OnEvent(PlaybackStartEventArgs eventArgs)
    {
        _paused[eventArgs.Session.Id] = false;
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

        // Without what came before, as after a restart of the server, nothing says that this has just changed.
        var known = _paused.TryGetValue(eventArgs.Session.Id, out var wasPaused);
        _paused[eventArgs.Session.Id] = eventArgs.IsPaused;
        return known && wasPaused != eventArgs.IsPaused
            ? SendAsync(eventArgs.IsPaused ? "playback.paused" : "playback.resumed", eventArgs)
            : Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task OnEvent(PlaybackStopEventArgs eventArgs)
    {
        _paused.TryRemove(eventArgs.Session.Id, out _);
        return SendAsync("playback.stopped", eventArgs, eventArgs.PlayedToCompletion);
    }

    private Task SendAsync(string type, PlaybackProgressEventArgs playback, bool? finished = null)
    {
        // The music of a page and the trailers are not what somebody sat down to watch.
        if (playback.Item is { IsThemeMedia: true } || playback.MediaInfo is not { } item)
        {
            return Task.CompletedTask;
        }

        var isEpisode = item.Type == BaseItemKind.Episode;
        return webhooks.SendAsync(type, new
        {
            User = playback.Users.Select(user => new { user.Id, Name = user.Username }).FirstOrDefault(),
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
