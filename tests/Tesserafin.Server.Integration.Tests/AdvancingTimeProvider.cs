using System;
using System.Threading;

namespace Tesserafin.Server.Integration.Tests;

/// <summary>Time that advances by a fixed step per read, so two reports never share a timestamp.</summary>
public sealed class AdvancingTimeProvider : TimeProvider
{
    private long _ticks = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero).UtcTicks;

    public override DateTimeOffset GetUtcNow()
        => new(Interlocked.Add(ref _ticks, TimeSpan.TicksPerSecond), TimeSpan.Zero);
}
