using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Model.Net;

namespace Tesserafin.Networking.LocalName;

/// <summary>
/// Answers the devices that ask the network who is <c>tesserafin.local</c> (multicast DNS, RFC 6762). A second server
/// of the same network becomes <c>tesserafin-2.local</c>.
/// </summary>
/// <param name="logger">The logger.</param>
/// <param name="getAddresses">Gives the addresses of this machine that the server listens on.</param>
internal sealed class LocalNameResponder(ILogger logger, Func<IReadOnlyList<IPData>> getAddresses)
{
    private const int Port = 5353;
    private static readonly IPAddress _group = new(new byte[] { 224, 0, 0, 251 });
    private static readonly TimeSpan _probeTime = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Answers until the server stops.
    /// </summary>
    /// <param name="cancellationToken">Ends the answers.</param>
    /// <returns>A task.</returns>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

            // The system often answers for its own name on this port. Both then hear every question.
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
            socket.Bind(new IPEndPoint(IPAddress.Any, Port));

            void Join(object? sender, EventArgs e) => JoinNetworks(socket);
            NetworkChange.NetworkAddressChanged += Join;
            try
            {
                JoinNetworks(socket);
                var name = await ChooseNameAsync(socket, cancellationToken).ConfigureAwait(false);
                logger.LogInformation("The home network finds this server under the name {LocalName}", name);
                await AnswerAsync(socket, name, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                NetworkChange.NetworkAddressChanged -= Join;
            }
        }
        catch (OperationCanceledException)
        {
            logger.LogDebug("The name of the server is no longer answered");
        }
        catch (SocketException ex)
        {
            logger.LogWarning(ex, "The home network cannot find this server by name. Its address still works");
        }
    }

    private List<IPData> GetNetworks()
        => getAddresses()
            .Where(i => i.SupportsMulticast && i.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(i.Address))
            .ToList();

    private void JoinNetworks(Socket socket)
    {
        foreach (var network in GetNetworks())
        {
            try
            {
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(_group, network.Index));
            }
            catch (SocketException ex)
            {
                // Joined already, or gone in the meantime.
                logger.LogDebug(ex, "The questions of the network {Interface} are not listened to", network.Name);
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Asks three times who has the name, and takes the next one when another machine answers. A machine that
    /// starts may not be on its network yet: until then there is nobody to ask.
    /// </summary>
    private async Task<string> ChooseNameAsync(Socket socket, CancellationToken cancellationToken)
    {
        while (GetNetworks().Count == 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
        }

        for (var number = 1; ; number++)
        {
            var name = number == 1 ? "tesserafin.local" : $"tesserafin-{number}.local";
            var isFree = true;
            for (var attempt = 0; attempt < 3 && isFree; attempt++)
            {
                foreach (var network in GetNetworks())
                {
                    Send(socket, LocalNameMessage.Ask(name), network.Index);
                }

                isFree = await IsFreeAsync(socket, name, cancellationToken).ConfigureAwait(false);
            }

            if (isFree)
            {
                return name;
            }
        }
    }

    private async Task<bool> IsFreeAsync(Socket socket, string name, CancellationToken cancellationToken)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        wait.CancelAfter(_probeTime);
        var buffer = new byte[9000];
        try
        {
            while (true)
            {
                var received = await ReceiveAsync(socket, buffer, wait.Token).ConfigureAwait(false);
                if (LocalNameMessage.TryReadAddress(buffer.AsSpan(0, received.ReceivedBytes), name, out var address)
                    && !GetNetworks().Exists(i => i.Address.Equals(address)))
                {
                    logger.LogInformation("Another machine, {Address}, has the name {LocalName}", address, name);
                    return false;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return true;
        }
    }

    private async Task AnswerAsync(Socket socket, string name, CancellationToken cancellationToken)
    {
        var buffer = new byte[9000];
        while (true)
        {
            var received = await ReceiveAsync(socket, buffer, cancellationToken).ConfigureAwait(false);
            if (LocalNameMessage.TryReadQuestion(buffer.AsSpan(0, received.ReceivedBytes), name, out var question))
            {
                Answer(socket, question, name, (IPEndPoint)received.RemoteEndPoint);
            }
        }
    }

    /// <summary>
    /// Waits for a message. An error, such as a network that goes away, does not end the wait.
    /// </summary>
    private async Task<SocketReceiveFromResult> ReceiveAsync(Socket socket, byte[] buffer, CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                return await socket.ReceiveFromAsync(buffer, new IPEndPoint(IPAddress.Any, 0), cancellationToken).ConfigureAwait(false);
            }
            catch (SocketException ex)
            {
                logger.LogDebug(ex, "A message of the network could not be read");
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private void Answer(Socket socket, LocalNameMessage.Question question, string name, IPEndPoint asker)
    {
        // The address of this machine on the network of the one that asks. Nobody else is answered.
        var network = GetNetworks().Find(i => i.Subnet.Contains(asker.Address));
        if (network is null)
        {
            return;
        }

        if (asker.Port == Port)
        {
            Send(socket, LocalNameMessage.Answer(name, network.Address), network.Index);
            return;
        }

        try
        {
            socket.SendTo(LocalNameMessage.AnswerPlain(question, name, network.Address), asker);
        }
        catch (SocketException ex)
        {
            logger.LogDebug(ex, "A program could not be answered");
        }
    }

    private void Send(Socket socket, byte[] message, int networkIndex)
    {
        try
        {
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, IPAddress.HostToNetworkOrder(networkIndex));
            socket.SendTo(message, new IPEndPoint(_group, Port));
        }
        catch (SocketException ex)
        {
            logger.LogDebug(ex, "Nothing could be sent on the network {Index}", networkIndex);
        }
    }
}
