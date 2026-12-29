using System.Threading;
using System.Threading.Tasks;

namespace Tesserafin.Controller.Setup;

/// <summary>
/// Tells whether what a server needs works: its folders, its posters, its video conversion and its backups.
/// </summary>
public interface ISetupCheck
{
    /// <summary>
    /// Checks the server as it is set up now.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What was found.</returns>
    Task<SetupReport> RunAsync(CancellationToken cancellationToken);
}
