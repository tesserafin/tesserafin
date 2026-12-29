using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Net;
using Tesserafin.Controller;
using Tesserafin.Controller.Extensions;
using Tesserafin.Model.ApiClient;
using IConfigurationManager = Tesserafin.Common.Configuration.IConfigurationManager;

namespace Tesserafin.Networking;

/// <summary>
/// Lets the applications of the home network find the server by themselves.
/// </summary>
/// <param name="logger">The logger.</param>
/// <param name="appHost">The server.</param>
/// <param name="configuration">The configuration of the server.</param>
/// <param name="startup">The configuration given at the start.</param>
public sealed class AutoDiscoveryHost(
    ILogger<AutoDiscoveryHost> logger,
    IServerApplicationHost appHost,
    IConfigurationManager configuration,
    IConfiguration startup) : BackgroundService
{
    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => startup.IsAutoDiscoveryEnabled(configuration.GetNetworkConfiguration())
            ? new DiscoveryResponder(logger, (asker, _) => Task.FromResult(Describe(asker))).RunAsync(stoppingToken)
            : Task.CompletedTask;

    private ServerDiscoveryInfo? Describe(IPAddress asker)
    {
        var address = appHost.GetSmartApiUrl(asker);
        if (string.IsNullOrEmpty(address))
        {
            logger.LogWarning("Unable to respond to server discovery request because the local ip address could not be determined");
            return null;
        }

        return new ServerDiscoveryInfo(address, appHost.SystemId, appHost.FriendlyName);
    }
}
