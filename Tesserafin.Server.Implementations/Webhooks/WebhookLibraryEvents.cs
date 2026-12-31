using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Webhooks;

namespace Tesserafin.Server.Implementations.Webhooks;

/// <summary>
/// Tells the other applications what the library has gained: one message for a whole season, not one for each episode,
/// and only once the server has found the names.
/// </summary>
public sealed class WebhookLibraryEvents : IHostedService, IDisposable
{
    /// <summary>
    /// How many are named in one message. It says how many there are in all.
    /// </summary>
    internal const int MaxNamed = 50;

    /// <summary>
    /// How long the library has to be quiet.
    /// </summary>
    internal static readonly TimeSpan Quiet = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long the first one waits at most, during a scan that takes hours.
    /// </summary>
    internal static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(10);

    private readonly IItemChangeEvents _changes;
    private readonly IItemLookupService _lookup;
    private readonly IWebhookManager _webhooks;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<WebhookLibraryEvents> _logger;
    private readonly ITimer _timer;
    private readonly Lock _gate = new();
    private readonly HashSet<Guid> _added = [];
    private DateTimeOffset _firstAdded;

    /// <summary>
    /// Initializes a new instance of the <see cref="WebhookLibraryEvents"/> class.
    /// </summary>
    /// <param name="changes">The changes of the library.</param>
    /// <param name="lookup">Finds the items.</param>
    /// <param name="webhooks">The applications.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="logger">The logger.</param>
    public WebhookLibraryEvents(
        IItemChangeEvents changes,
        IItemLookupService lookup,
        IWebhookManager webhooks,
        TimeProvider timeProvider,
        ILogger<WebhookLibraryEvents> logger)
    {
        _changes = changes;
        _lookup = lookup;
        _webhooks = webhooks;
        _timeProvider = timeProvider;
        _logger = logger;
        _timer = timeProvider.CreateTimer(_ => _ = FlushAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _changes.ItemAdded += OnItemAdded;
        _changes.ItemUpdated += OnItemUpdated;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _changes.ItemAdded -= OnItemAdded;
        _changes.ItemUpdated -= OnItemUpdated;
        _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose() => _timer.Dispose();

    private void OnItemAdded(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is not (Video or Audio or Photo or Book) || e.Item.IsVirtualItem || e.Item.ExtraType is not null || e.Item.SourceType != SourceType.Library)
        {
            return;
        }

        lock (_gate)
        {
            if (_added.Count == 0)
            {
                _firstAdded = _timeProvider.GetUtcNow();
            }

            _added.Add(e.Item.Id);
            Wait();
        }
    }

    private void OnItemUpdated(object? sender, ItemChangeEventArgs e)
    {
        lock (_gate)
        {
            if (_added.Contains(e.Item.Id))
            {
                Wait();
            }
        }
    }

    private void Wait()
    {
        var left = _firstAdded + MaxWait - _timeProvider.GetUtcNow();
        _timer.Change(left < TimeSpan.Zero ? TimeSpan.Zero : left < Quiet ? left : Quiet, Timeout.InfiniteTimeSpan);
    }

    private async Task FlushAsync()
    {
        Guid[] added;
        DateTimeOffset firstAdded;
        lock (_gate)
        {
            added = [.. _added];
            firstAdded = _firstAdded;
            _added.Clear();
        }

        try
        {
            var items = _lookup.GetItemsById(added).Values.OrderBy(item => item.SortName, StringComparer.OrdinalIgnoreCase).ToArray();

            // The names come after the files, and a slow provider can keep the library quiet meanwhile.
            if (_timeProvider.GetUtcNow() < firstAdded + MaxWait && items.Any(item => item.DateLastRefreshed == default))
            {
                PutBack(firstAdded);
            }
            else if (items.Length > 0)
            {
                await _webhooks.SendAsync("library.added", new { Total = items.Length, Items = items.Take(MaxNamed).Select(Describe) }).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "The other applications were not told what the library has gained");
            PutBack(_timeProvider.GetUtcNow());
        }

        void PutBack(DateTimeOffset since)
        {
            lock (_gate)
            {
                _added.UnionWith(added);
                _firstAdded = since;
                Wait();
            }
        }
    }

    private static WebhookItem Describe(BaseItem item)
    {
        // A piece of music has the numbers of its disc and of its track there.
        var episode = item as Episode;
        return new(
            item.Id,
            item.GetBaseItemKind().ToString(),
            item.Name,
            item.ProductionYear,
            episode?.SeriesName,
            episode?.ParentIndexNumber,
            episode?.IndexNumber,
            (item as Audio)?.Album,
            item.RunTimeTicks / TimeSpan.TicksPerSecond);
    }
}
