using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Tesserafin.Server.Implementations.Tests.Data;

/// <summary>
/// Fails every save of the contexts it is added to, after any statement the caller ran before it.
/// </summary>
internal sealed class FailingSaveInterceptor : SaveChangesInterceptor
{
    private int _failures;

    public int Failures => _failures;

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Interlocked.Increment(ref _failures);
        throw new InvalidOperationException("Injected save failure.");
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _failures);
        throw new InvalidOperationException("Injected save failure.");
    }
}
