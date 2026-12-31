using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Capture;

internal static class StreamExtensions
{
    /// <summary>
    /// Copies a stream that announces no size, or the wrong one, up to a limit.
    /// </summary>
    /// <param name="source">The stream.</param>
    /// <param name="destination">Where it goes.</param>
    /// <param name="maxBytes">The most bytes accepted.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public static async Task CopyCappedAsync(this Stream source, Stream destination, long maxBytes, CancellationToken cancellationToken)
    {
        var chunk = new byte[81920];
        var total = 0L;
        int read;
        while ((read = await source.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                throw new CaptureException(AdoptionFailureReason.LimitExceeded);
            }

            await destination.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
    }
}
