using System;
using System.Threading;
using System.Threading.Tasks;

namespace Tesserafin.Controller.MediaSegments;

/// <summary>
/// Finds the intros and the credits of the series by what their episodes have in common.
/// </summary>
public interface ISegmentFinder
{
    /// <summary>
    /// Looks at the episodes that are new or changed since the last time, and stores what it finds.
    /// </summary>
    /// <param name="progress">The progress, out of 100.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that ends with the last episode.</returns>
    Task FindAsync(IProgress<double> progress, CancellationToken cancellationToken);
}
