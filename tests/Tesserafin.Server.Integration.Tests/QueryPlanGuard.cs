using System;
using Tesserafin.Server.Integration.Tests;
using Tesserafin.Server.Integration.Tests.Data;
using Xunit;

[assembly: AssemblyFixture(typeof(QueryPlanGuard))]

namespace Tesserafin.Server.Integration.Tests;

/// <summary>
/// Checks every statement that the servers of these tests run. The run fails when one of them reads a whole
/// table, or everything a user or a library has, again for each row: it would take minutes in a large library.
/// </summary>
public sealed class QueryPlanGuard : IDisposable
{
    /// <summary>
    /// Gets the plans of the statements.
    /// </summary>
    public static QueryPlans Plans { get; } = new();

    /// <inheritdoc />
    public void Dispose() => Assert.Empty(Plans.RepeatedReads);
}
