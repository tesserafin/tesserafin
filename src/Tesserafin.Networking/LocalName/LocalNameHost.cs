using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Configuration;
using Tesserafin.Common.Net;

namespace Tesserafin.Networking.LocalName;

/// <summary>
/// Lets a browser of the home network open the server by name, at <c>http://tesserafin.local:8096</c>.
/// </summary>
/// <param name="logger">The logger.</param>
/// <param name="configuration">The configuration of the server.</param>
/// <param name="network">The network of the server.</param>
public sealed class LocalNameHost(ILogger<LocalNameHost> logger, IConfigurationManager configuration, INetworkManager network) : BackgroundService
{
    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => configuration.GetNetworkConfiguration().AutoDiscovery
            ? new LocalNameResponder(logger, network.GetInternalBindAddresses).RunAsync(stoppingToken)
            : Task.CompletedTask;
}
