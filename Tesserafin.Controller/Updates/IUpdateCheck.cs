using System.Threading;
using System.Threading.Tasks;

namespace Tesserafin.Controller.Updates;

/// <summary>
/// Tells whether a newer version of the server has been published.
/// </summary>
public interface IUpdateCheck
{
    /// <summary>
    /// Compares the version of this server with the published ones.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What is known. It never throws because the network is down.</returns>
    Task<UpdateReport> CheckAsync(CancellationToken cancellationToken);
}
