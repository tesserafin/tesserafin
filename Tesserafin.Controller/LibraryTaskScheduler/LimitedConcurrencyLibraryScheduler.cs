using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Configuration;

namespace Tesserafin.Controller.LibraryTaskScheduler;

/// <summary>
/// Runs library work on several items at a time, within one limit for the whole server.
/// </summary>
/// <remarks>
/// A caller always works through its own items, and free workers join it. So work can start more work, a
/// series its seasons for example, and still run in parallel: nobody waits for a worker to become free.
/// </remarks>
public sealed class LimitedConcurrencyLibraryScheduler : ILimitedConcurrencyLibraryScheduler
{
    private readonly IHostApplicationLifetime _hostApplicationLifetime;
    private readonly ILogger<LimitedConcurrencyLibraryScheduler> _logger;
    private readonly IServerConfigurationManager _serverConfigurationManager;

    /// <summary>The workers that currently help a caller.</summary>
    private int _helpers;

    /// <summary>
    /// Initializes a new instance of the <see cref="LimitedConcurrencyLibraryScheduler"/> class.
    /// </summary>
    /// <param name="hostApplicationLifetime">The hosting lifetime.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="serverConfigurationManager">The server configuration manager.</param>
    public LimitedConcurrencyLibraryScheduler(
        IHostApplicationLifetime hostApplicationLifetime,
        ILogger<LimitedConcurrencyLibraryScheduler> logger,
        IServerConfigurationManager serverConfigurationManager)
    {
        _hostApplicationLifetime = hostApplicationLifetime;
        _logger = logger;
        _serverConfigurationManager = serverConfigurationManager;
    }

    /// <summary>Gets how many items may be processed at a time.</summary>
    private int Limit
    {
        get
        {
            var configured = _serverConfigurationManager.Configuration.LibraryScanFanoutConcurrency;
            return configured > 0 ? configured : Math.Max(2, Environment.ProcessorCount / 2);
        }
    }

    /// <inheritdoc/>
    public async Task Enqueue<T>(T[] data, Func<T, IProgress<double>, Task> worker, IProgress<double> progress, CancellationToken cancellationToken)
    {
        var remaining = new ConcurrentQueue<T>(data);
        var helpers = new ConcurrentQueue<Task>();
        var total = new TotalProgress(data.Length, progress);

        await WorkAsync().ConfigureAwait(false);

        // A helper can bring in another one until the last item is taken, hence the loop.
        while (helpers.TryDequeue(out var helper))
        {
            await helper.ConfigureAwait(false);
        }

        progress.Report(100);

        async Task WorkAsync()
        {
            while (!cancellationToken.IsCancellationRequested
                && !_hostApplicationLifetime.ApplicationStopping.IsCancellationRequested
                && remaining.TryDequeue(out var item))
            {
                if (!remaining.IsEmpty && TryTakeHelper())
                {
                    helpers.Enqueue(Task.Run(HelpAsync, CancellationToken.None));
                }

                var itemProgress = new ItemProgress(total);
                try
                {
                    await worker(item, itemProgress).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // The loop ends on its own condition.
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error while performing a library operation");
                }

                itemProgress.Report(100);
            }
        }

        async Task HelpAsync()
        {
            try
            {
                await WorkAsync().ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Decrement(ref _helpers);
            }
        }
    }

    private bool TryTakeHelper()
    {
        // The caller is itself one of the workers the limit counts.
        if (Interlocked.Increment(ref _helpers) < Limit)
        {
            return true;
        }

        Interlocked.Decrement(ref _helpers);
        return false;
    }

    /// <summary>The average progress of all items.</summary>
    private sealed class TotalProgress(int items, IProgress<double> progress)
    {
        private readonly Lock _lock = new();
        private double _sum;

        public void Add(double percent)
        {
            lock (_lock)
            {
                _sum += percent;
                progress.Report(_sum / items);
            }
        }
    }

    /// <summary>The progress of one item, passed on in whole percents.</summary>
    private sealed class ItemProgress(TotalProgress total) : IProgress<double>
    {
        private double _reported;

        public void Report(double value)
        {
            var rounded = Math.Round(value);
            var previous = Interlocked.Exchange(ref _reported, rounded);
            if (rounded != previous)
            {
                total.Add(rounded - previous);
            }
        }
    }
}
