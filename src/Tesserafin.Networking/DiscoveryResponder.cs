using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Model.ApiClient;

namespace Tesserafin.Networking;

/// <summary>
/// Answers the applications that ask the network which servers there are.
/// </summary>
/// <param name="logger">The logger.</param>
/// <param name="describe">Describes the server to the address that asks, or gives nothing to leave it unanswered.</param>
internal sealed class DiscoveryResponder(ILogger logger, Func<IPAddress, CancellationToken, Task<ServerDiscoveryInfo?>> describe)
{
    private const int Port = 7359;

    /// <summary>
    /// Answers until the server stops.
    /// </summary>
    /// <param name="cancellationToken">Ends the answers.</param>
    /// <returns>A task.</returns>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var client = new UdpClient(new IPEndPoint(IPAddress.Any, Port));
            while (true)
            {
                try
                {
                    var question = await client.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                    if (Encoding.UTF8.GetString(question.Buffer).Contains("who is TesserafinServer?", StringComparison.OrdinalIgnoreCase)
                        && await describe(question.RemoteEndPoint.Address, cancellationToken).ConfigureAwait(false) is { } server)
                    {
                        await client.SendAsync(JsonSerializer.SerializeToUtf8Bytes(server).AsMemory(), question.RemoteEndPoint, cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "A question of an application could not be read or answered");
                }
            }
        }
        catch (OperationCanceledException)
        {
            logger.LogDebug("The applications are no longer answered");
        }
        catch (SocketException ex)
        {
            logger.LogError(ex, "The applications cannot find this server by themselves: port {Port} cannot be used", Port);
        }
    }
}
