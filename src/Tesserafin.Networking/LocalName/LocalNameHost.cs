using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Net;
using Tesserafin.Controller.Extensions;

namespace Tesserafin.Networking.LocalName;

/// <summary>
/// Lets a browser of the home network open the server by name, at <c>http://tesserafin.local:8096</c>.
/// </summary>
/// <param name="logger">The logger.</param>
/// <param name="startup">The configuration given at the start.</param>
/// <param name="network">The network of the server.</param>
public sealed class LocalNameHost(
    ILogger<LocalNameHost> logger,
    IConfiguration startup,
    INetworkManager network) : BackgroundService
{
    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => startup.IsAutoDiscoveryEnabled()
            ? new LocalNameResponder(logger, network.GetInternalBindAddresses).RunAsync(stoppingToken)
            : Task.CompletedTask;
}
