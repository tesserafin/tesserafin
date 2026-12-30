using System.Collections.Generic;
using System.Net;
using Tesserafin.Model.Net;

namespace Tesserafin.Common.Net
{
    /// <summary>
    /// Interface for the NetworkManager class.
    /// </summary>
    public interface INetworkManager
    {
        /// <summary>
        /// Selects the address of the server to give to a device.
        /// </summary>
        /// <param name="device">The address of the device.</param>
        /// <returns>An IP address, in brackets for IPv6.</returns>
        string GetServerAddress(IPAddress device);

        /// <summary>
        /// Gets the address of the server on the Internet, if one of its interfaces has it.
        /// </summary>
        /// <returns>An IPv4 address, or <c>null</c> behind a router.</returns>
        IPAddress? GetPublicAddress();

        /// <summary>
        /// Returns true if the address is part of the home network.
        /// </summary>
        /// <param name="address">IP address or host name to check.</param>
        /// <returns>True if endpoint is within the home network.</returns>
        bool IsInLocalNetwork(string address);

        /// <summary>
        /// Returns true if the address is part of the home network.
        /// </summary>
        /// <param name="address">IP to check.</param>
        /// <returns>True if endpoint is within the home network.</returns>
        bool IsInLocalNetwork(IPAddress address);

        /// <summary>
        /// Returns the addresses of the server in the home network.
        /// </summary>
        /// <returns>The addresses.</returns>
        IReadOnlyList<IPData> GetInternalBindAddresses();

        /// <summary>
        /// Checks if <paramref name="remoteIP"/> may reach the server.
        /// </summary>
        /// <param name="remoteIP">IP address of the device.</param>
        /// <returns><c>true</c> if the device is at home, or if access from outside is on.</returns>
        bool IsAccessAllowed(IPAddress remoteIP);
    }
}
