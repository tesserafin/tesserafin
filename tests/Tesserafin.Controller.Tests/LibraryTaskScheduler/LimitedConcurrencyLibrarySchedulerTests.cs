using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller.LibraryTaskScheduler;
using Xunit;

namespace Tesserafin.Controller.Tests.LibraryTaskScheduler;

public sealed class LimitedConcurrencyLibrarySchedulerTests : IDisposable
{
    private readonly CancellationTokenSource _stopping = new();

    public void Dispose() => _stopping.Dispose();

    /// <summary>
    /// A scan starts from one item, the root, whose libraries hold everything else. Work started by work must
    /// run in parallel, or a whole library is scanned on one thread.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Fact(Timeout = 30_000)]
    public async Task NestedWork_RunsInParallel_WithinTheLimit()
    {
        var scheduler = CreateScheduler(3);
        var allBusy = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = 0;
        var most = 0;
        var done = new ConcurrentBag<int>();
        var cancellationToken = TestContext.Current.CancellationToken;

        async Task WorkOn(int item)
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref most, now);
            if (now == 3)
            {
                allBusy.TrySetResult();
            }

            // Only three items at the same time get past this line.
            await allBusy.Task.WaitAsync(cancellationToken);
            Interlocked.Decrement(ref running);
            done.Add(item);
        }

        await Run(scheduler, [0], _ => Run(scheduler, Enumerable.Range(0, 30).ToArray(), WorkOn, cancellationToken), cancellationToken);

        Assert.Equal(3, most);
        Assert.Equal(Enumerable.Range(0, 30), done.Order());
    }

    [Fact(Timeout = 30_000)]
    public async Task LimitOfOne_KeepsTheOrder()
    {
        var order = new ConcurrentQueue<int>();

        await Run(
            CreateScheduler(1),
            [1, 2, 3],
            async item =>
            {
                await Task.Yield();
                order.Enqueue(item);
            },
            TestContext.Current.CancellationToken);

        Assert.Equal([1, 2, 3], order);
    }

    [Fact(Timeout = 30_000)]
    public async Task FailedItem_DoesNotStopTheOthers()
    {
        var done = new ConcurrentBag<int>();

        await Run(
            CreateScheduler(2),
            [1, 2, 3],
            item =>
            {
                if (item == 2)
                {
                    throw new InvalidOperationException("A broken file.");
                }

                done.Add(item);
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        Assert.Equal([1, 3], done.Order());
    }

    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelledOrStoppingServer_TakesNoFurtherItem(bool serverStops)
    {
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var started = 0;

        await CreateScheduler(1).Enqueue(
            [1, 2, 3],
            async (_, _) =>
            {
                started++;
                await (serverStops ? _stopping : cancelled).CancelAsync();
                throw new OperationCanceledException();
            },
            new Recorder(),
            cancelled.Token);

        Assert.Equal(1, started);
    }

    [Fact(Timeout = 30_000)]
    public async Task Progress_IsTheAverageOfTheItems()
    {
        var progress = new Recorder();

        await CreateScheduler(1).Enqueue(
            [1, 2],
            (_, item) =>
            {
                item.Report(50);
                item.Report(50.2);
                return Task.CompletedTask;
            },
            progress,
            TestContext.Current.CancellationToken);

        Assert.Equal([25, 50, 75, 100, 100], progress.Values);
    }

    private static Task Run(LimitedConcurrencyLibraryScheduler scheduler, int[] items, Func<int, Task> work, CancellationToken cancellationToken)
        => scheduler.Enqueue(items, (item, _) => work(item), new Recorder(), cancellationToken);

    [Theory]
    [InlineData(1, 2)]
    [InlineData(4, 2)]
    [InlineData(12, 6)]
    [InlineData(48, 8)]
    public void DefaultLimit_ManyCores_StaysWithinWhatADiskCanServe(int cores, int expected)
    {
        Assert.Equal(expected, LimitedConcurrencyLibraryScheduler.DefaultLimit(cores));
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while (value > (seen = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, seen) != seen)
        {
        }
    }

    private LimitedConcurrencyLibraryScheduler CreateScheduler(int limit)
    {
        var lifetime = new Mock<IHostApplicationLifetime>();
        lifetime.Setup(l => l.ApplicationStopping).Returns(_stopping.Token);

        return new LimitedConcurrencyLibraryScheduler(lifetime.Object, NullLogger<LimitedConcurrencyLibraryScheduler>.Instance) { Limit = limit };
    }

    private sealed class Recorder : IProgress<double>
    {
        public ConcurrentQueue<double> Values { get; } = new();

        public void Report(double value) => Values.Enqueue(value);
    }
}
