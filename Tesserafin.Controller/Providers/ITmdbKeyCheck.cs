using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Model.MetadataProviders;

namespace Tesserafin.Controller.Providers;

/// <summary>
/// Asks TMDb whether it accepts an API key.
/// </summary>
public interface ITmdbKeyCheck
{
    /// <summary>
    /// Checks a key. Nothing is stored.
    /// </summary>
    /// <param name="apiKey">The key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The state of the key.</returns>
    Task<ProviderKeyState> CheckAsync(string? apiKey, CancellationToken cancellationToken);
}
