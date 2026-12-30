using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Net;
using Tesserafin.Model.Net;

namespace Tesserafin.Networking.Manager;

/// <summary>
/// Immutable view of the server's network: its own addresses and the subnets of the home, derived from one
/// <see cref="NetworkConfiguration"/> and one interface discovery.
/// </summary>
/// <remarks>
/// Every decision about one request reads a single instance, so a concurrent configuration or interface change can
/// never mix old and new values.
/// </remarks>
public sealed class NetworkTopology
{
    /// <summary>
    /// The host side of the containers' links on Linux: an address on it is of no use to another device. The name of
    /// the interfaces of Hyper-V on Windows, vEthernet, differs by its case only, and one of them may lead to the home.
    /// </summary>
    private const string ContainerLinkPrefix = "veth";

    /// <summary>
    /// The start of the names of the interfaces of Tailscale, a private network between the devices of a person.
    /// </summary>
    private const string TailscalePrefix = "tailscale";

    private static readonly IPNetwork[] _homeRanges =
    [
        NetworkConstants.IPv4RFC5735Loopback,
        NetworkConstants.IPv4RFC1918PrivateClassA,
        NetworkConstants.IPv4RFC1918PrivateClassB,
        NetworkConstants.IPv4RFC1918PrivateClassC,
        NetworkConstants.IPv6RFC4291Loopback,
        NetworkConstants.IPv6RFC4291SiteLocal,
        NetworkConstants.IPv6RFC4193UniqueLocal
    ];

    /// <summary>
    /// The IPv4 ranges that no router of the Internet knows.
    /// </summary>
    private static readonly IPNetwork[] _notOnTheInternet =
    [
        NetworkConstants.IPv4RFC5735Loopback,
        NetworkConstants.IPv4RFC1918PrivateClassA,
        NetworkConstants.IPv4RFC1918PrivateClassB,
        NetworkConstants.IPv4RFC1918PrivateClassC,
        NetworkConstants.IPv4RFC3927LinkLocal,
        NetworkConstants.IPv4RFC6598Shared
    ];

    private readonly ILogger _logger;

    private NetworkTopology(
        ILogger logger,
        bool enableRemoteAccess,
        IReadOnlyList<IPData> interfaces,
        IReadOnlyList<IPNetwork> lanSubnets,
        IReadOnlyList<IPNetwork> excludedSubnets)
    {
        _logger = logger;
        EnableRemoteAccess = enableRemoteAccess;
        Interfaces = interfaces;
        LanSubnets = lanSubnets;
        ExcludedSubnets = excludedSubnets;
    }

    /// <summary>
    /// Gets a value indicating whether connections from outside the home may be accepted.
    /// </summary>
    public bool EnableRemoteAccess { get; }

    /// <summary>
    /// Gets the addresses of the server.
    /// </summary>
    public IReadOnlyList<IPData> Interfaces { get; }

    /// <summary>
    /// Gets the subnets of the home: the configured ones, or those that the server found.
    /// </summary>
    public IReadOnlyList<IPNetwork> LanSubnets { get; }

    /// <summary>
    /// Gets the subnets excluded from the home.
    /// </summary>
    public IReadOnlyList<IPNetwork> ExcludedSubnets { get; }

    /// <summary>
    /// Builds a topology from a configuration and a set of discovered interfaces.
    /// </summary>
    /// <param name="config">The network configuration.</param>
    /// <param name="discoveredInterfaces">The interfaces read from the host.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The topology.</returns>
    public static NetworkTopology Create(NetworkConfiguration config, IReadOnlyList<IPData> discoveredInterfaces, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(discoveredInterfaces);
        ArgumentNullException.ThrowIfNull(logger);

        // Several interfaces may share an address.
        var interfaces = discoveredInterfaces
            .Where(x => !x.Name.StartsWith(ContainerLinkPrefix, StringComparison.Ordinal))
            .DistinctBy(x => x.Address)
            .ToArray();
        var (lanSubnets, excludedSubnets) = ParseLan(config.LocalNetworkSubnets, interfaces, logger);

        return new NetworkTopology(logger, config.EnableRemoteAccess, interfaces, lanSubnets, excludedSubnets);
    }

    /// <summary>
    /// Gets the address that Kestrel listens on: every one of the machine, in the families that its system knows.
    /// </summary>
    /// <returns>The address to bind.</returns>
    public static IPData GetListenAddress()
        => Socket.OSSupportsIPv6
            // Kestrel opens it for both families.
            ? new IPData(IPAddress.IPv6Any, NetworkConstants.IPv6Any)
            : new IPData(IPAddress.Any, NetworkConstants.IPv4Any);

    /// <summary>
    /// Gets the addresses of the server inside the home, ordered by interface index.
    /// </summary>
    /// <returns>The addresses.</returns>
    public IReadOnlyList<IPData> GetInternalBindAddresses()
        => Interfaces.Where(x => IsInLocalNetwork(x.Address)).OrderBy(x => x.Index).ToList();

    /// <summary>
    /// Determines whether an address belongs to the home.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns><c>true</c> for loopback and for addresses in a home subnet but in no excluded subnet.</returns>
    public bool IsInLocalNetwork(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        address = Normalize(address);
        return IPAddress.IsLoopback(address)
            || (LanSubnets.Any(x => x.Contains(address)) && !ExcludedSubnets.Any(x => x.Contains(address)));
    }

    /// <summary>
    /// Decides whether a device may reach the server.
    /// </summary>
    /// <param name="remoteIP">The address of the device.</param>
    /// <returns><c>true</c> if the device is at home, or if access from outside is on.</returns>
    public bool IsAccessAllowed(IPAddress remoteIP) => EnableRemoteAccess || IsInLocalNetwork(remoteIP);

    /// <summary>
    /// Selects the address of the server to give to a device.
    /// </summary>
    /// <param name="device">The address of the device.</param>
    /// <returns>An IP address, in brackets for IPv6.</returns>
    public string GetServerAddress(IPAddress device)
    {
        ArgumentNullException.ThrowIfNull(device);

        device = Normalize(device);
        if (IPAddress.IsLoopback(device))
        {
            return NetworkUtils.FormatIPString(device);
        }

        var isAtHome = IsInLocalNetwork(device);
        var sharedLinks = Interfaces.Where(x => x.Subnet.Contains(device)).Select(x => x.Index).ToHashSet();

        // An IPv6 address often changes each day, and an IPv4 one is known to every device: it comes first.
        var address = Interfaces
            .Where(x => !IPAddress.IsLoopback(x.Address) && !IsLinkLocal(x.Address))
            .OrderByDescending(x => IsInLocalNetwork(x.Address) == isAtHome)
            .ThenByDescending(x => sharedLinks.Contains(x.Index))
            .ThenByDescending(x => x.AddressFamily == AddressFamily.InterNetwork)
            .ThenByDescending(x => x.Subnet.PrefixLength)
            .ThenBy(x => x.Index)
            .Select(x => x.Address)
            .FirstOrDefault();

        if (address is null)
        {
            _logger.LogWarning("The server has no address to give to {Device}", device);
            address = IPAddress.Loopback;
        }

        return NetworkUtils.FormatIPString(address);
    }

    /// <summary>
    /// Gets the address of the server on the Internet, if one of its interfaces has it.
    /// </summary>
    /// <returns>An IPv4 address, or <c>null</c> behind a router.</returns>
    public IPAddress? GetPublicAddress()
        => Interfaces
            .Where(x => x.AddressFamily == AddressFamily.InterNetwork && !_notOnTheInternet.Any(range => range.Contains(x.Address)))
            .OrderBy(x => x.Index)
            .Select(x => x.Address)
            .FirstOrDefault();

    /// <summary>
    /// Writes the topology to the log.
    /// </summary>
    /// <param name="logLevel">The level to log at.</param>
    public void Log(LogLevel logLevel)
    {
        if (!_logger.IsEnabled(logLevel))
        {
            return;
        }

        _logger.Log(logLevel, "Subnets of the home: {Subnets}, except {Exclusions}", LanSubnets.Select(x => x.ToString()), ExcludedSubnets.Select(x => x.ToString()));
        _logger.Log(logLevel, "Addresses of the server: {Addresses}", Interfaces.Select(x => x.Address));
        _logger.Log(logLevel, "Access from outside the home is {State}", EnableRemoteAccess ? "on" : "off");
    }

    private static (IReadOnlyList<IPNetwork> Lan, IReadOnlyList<IPNetwork> Excluded) ParseLan(string[] subnets, IPData[] interfaces, ILogger logger)
    {
        IReadOnlyList<IPNetwork> lan = NetworkUtils.TryParseToSubnets(subnets, out var configured, false, logger) && configured.Count > 0
            ? configured.Select(x => x.Subnet).ToArray()
            : [.. _homeRanges, .. FindIPv6HomeSubnets(interfaces), .. FindTailscaleSubnets(interfaces)];
        IReadOnlyList<IPNetwork> excluded = NetworkUtils.TryParseToSubnets(subnets, out var exclusions, true, logger)
            ? exclusions.Select(x => x.Subnet).ToArray()
            : [];

        return (lan, excluded);
    }

    /// <summary>
    /// Finds the IPv4 range of Tailscale. An Internet provider may use the same one for its clients, so it is of the
    /// home only on a server that has Tailscale. Its IPv6 addresses are private ones.
    /// </summary>
    private static IPNetwork[] FindTailscaleSubnets(IPData[] interfaces)
        => interfaces.Any(x => x.Name.StartsWith(TailscalePrefix, StringComparison.OrdinalIgnoreCase)) ? [NetworkConstants.IPv4RFC6598Shared] : [];

    /// <summary>
    /// Finds the public IPv6 subnets of the home. The devices of a home have public IPv6 addresses, which look like any
    /// other. Those of an interface that also has a private IPv4 address are behind the same router.
    /// </summary>
    private static IEnumerable<IPNetwork> FindIPv6HomeSubnets(IPData[] interfaces)
    {
        var privateLinks = interfaces
            .Where(x => x.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(x.Address) && _homeRanges.Any(range => range.Contains(x.Address)))
            .Select(x => x.Index)
            .ToHashSet();

        // A device of a home has 64 bits of its own. The system may report a single address instead.
        return interfaces
            .Where(x => x.AddressFamily == AddressFamily.InterNetworkV6 && privateLinks.Contains(x.Index) && !_homeRanges.Any(range => range.Contains(x.Address)))
            .Select(x => new IPNetwork(x.Address, Math.Min(x.Subnet.PrefixLength, 64)))
            .Distinct();
    }

    /// <summary>
    /// Gives its IPv4 form to an address that Kestrel received on a socket of both families.
    /// </summary>
    private static IPAddress Normalize(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private static bool IsLinkLocal(IPAddress address)
        => NetworkConstants.IPv4RFC3927LinkLocal.Contains(address) || address.IsIPv6LinkLocal;
}
