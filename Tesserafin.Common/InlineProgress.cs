using System;

namespace Tesserafin.Common;

/// <summary>
/// Reports progress at once, on the caller's thread. <see cref="Progress{T}"/> reports later, on another thread: the
/// values of a task then arrive in any order, and some after its end.
/// </summary>
/// <param name="report">What to do with each value.</param>
public sealed class InlineProgress(Action<double> report) : IProgress<double>
{
    /// <inheritdoc />
    public void Report(double value) => report(value);
}
