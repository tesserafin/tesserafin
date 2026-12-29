using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.ApiClient;
using Tesserafin.Model.Net;
using Tesserafin.Model.System;
using Tesserafin.Networking.LocalName;
using Tesserafin.Networking.Manager;

namespace Tesserafin.Networking;

/// <summary>
/// Lets the home network find a server that runs in a container, where the questions of the network do not arrive.
/// It runs beside the server, on the network of the machine, and knows nothing but the port of the server.
/// </summary>
/// <param name="logger">The logger.</param>
/// <param name="client">The client that asks the server for its name.</param>
/// <param name="port">The port of the server on this machine.</param>
public sealed class HomeNetworkCompanion(ILogger<HomeNetworkCompanion> logger, HttpClient client, int port)
{
    private readonly SystemNetworkInterfaceSource _source = new(logger);

    /// <summary>
    /// Answers the applications and the browsers until it is stopped.
    /// </summary>
    /// <param name="cancellationToken">Ends the answers.</param>
    /// <returns>A task.</returns>
    public Task RunAsync(CancellationToken cancellationToken)
        => Task.WhenAll(
            new LocalNameResponder(logger, GetAddresses).RunAsync(cancellationToken),
            new DiscoveryResponder(logger, DescribeAsync).RunAsync(cancellationToken));

    // The first interfaces are those of the machine: a system may listen to twenty networks only, and Docker adds many.
    private IReadOnlyList<IPData> GetAddresses() => _source.GetInterfaces(true, false).OrderBy(i => i.Index).ToList();

    private async Task<ServerDiscoveryInfo?> DescribeAsync(IPAddress asker, CancellationToken cancellationToken)
    {
        var network = GetAddresses().FirstOrDefault(i => i.Subnet.Contains(asker));
        if (network is null)
        {
            return null;
        }

        try
        {
            var server = await client.GetFromJsonAsync<PublicSystemInfo>(new Uri($"http://127.0.0.1:{port}/System/Info/Public"), JsonDefaults.Options, cancellationToken).ConfigureAwait(false);
            return server is { Id: { } id, ServerName: { } name } ? new ServerDiscoveryInfo($"http://{network.Address}:{port}", id, name) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(ex, "The server does not answer on port {Port}: the applications are not told about it", port);
            return null;
        }
    }
}
