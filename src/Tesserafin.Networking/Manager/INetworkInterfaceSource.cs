using System.Collections.Generic;
using Tesserafin.Model.Net;

namespace Tesserafin.Networking.Manager;

/// <summary>
/// Supplies the host network interface addresses a <see cref="NetworkTopology"/> is built from.
/// </summary>
public interface INetworkInterfaceSource
{
    /// <summary>
    /// Reads the usable interface addresses of the host.
    /// </summary>
    /// <returns>The interface addresses, never empty.</returns>
    IReadOnlyList<IPData> GetInterfaces();
}
