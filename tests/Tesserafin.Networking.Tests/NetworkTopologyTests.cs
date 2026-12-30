using System.Linq;
using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Tesserafin.Common.Net;
using Tesserafin.Networking.Manager;
using Xunit;

namespace Tesserafin.Networking.Tests
{
    public class NetworkTopologyTests
    {
        /// <summary>
        /// A usual home: both families, with a public and a private IPv6 address on the same link.
        /// </summary>
        private const string Home = "127.0.0.1/8,1,lo|::1/128,1,lo|192.168.1.20/24,2,eth0|fe80::20/64,2,eth0|2001:db8:1:2::20/64,2,eth0|fd12::20/64,2,eth0";

        [Theory]
        [InlineData("192.168.2.1/24", "192.168.2.123")]
        [InlineData("192.168.2.1/24, !192.168.2.122/32", "192.168.2.123")]
        [InlineData("fd23:184f:2029:0::/56", "fd23:184f:2029:0:3139:7386:67d7:d517")]
        [InlineData("fd23:184f:2029:0::/56, !fd23:184f:2029:0:3139:7386:67d7:d518/128", "fd23:184f:2029:0:3139:7386:67d7:d517")]
        public void IsInLocalNetwork_ConfiguredSubnet_Contains(string subnets, string address)
            => Assert.True(Create(Home, subnets).IsInLocalNetwork(IPAddress.Parse(address)));

        [Theory]
        [InlineData("192.168.10.0/24", "192.168.11.1")]
        [InlineData("192.168.10.0/24, !192.168.10.60/32", "192.168.10.60")]
        [InlineData("192.168.10.0/24", "fd23:184f:2029:0:3139:7386:67d7:d517")]
        [InlineData("192.168.10.0/24", "2001:db8:1:2::99")]
        [InlineData("fd23:184f:2029:0::/56", "fd24:184f:2029:0:3139:7386:67d7:d517")]
        [InlineData("fd23:184f:2029:0::/56, !fd23:184f:2029:0:3139:7386:67d7:d500/120", "fd23:184f:2029:0:3139:7386:67d7:d517")]
        [InlineData("fd23:184f:2029:0::/56", "192.168.10.60")]
        [InlineData("2001:abcd:abcd:6b40::0/60", "192.168.10.60")]
        public void IsInLocalNetwork_ConfiguredSubnet_DoesNotContain(string subnets, string address)
            => Assert.False(Create(Home, subnets).IsInLocalNetwork(IPAddress.Parse(address)));

        [Theory]
        [InlineData("127.0.0.1", true)]
        [InlineData("::1", true)]
        [InlineData("192.168.1.30", true)]
        [InlineData("::ffff:192.168.1.30", true)]
        [InlineData("10.4.5.6", true)]
        [InlineData("172.16.0.9", true)]
        [InlineData("fe80::99", true)]
        [InlineData("fd12::99", true)]
        [InlineData("2001:db8:1:2::99", true)]
        [InlineData("2001:db8:1:3::99", false)]
        [InlineData("2001:db8:ffff::1", false)]
        [InlineData("203.0.113.7", false)]
        [InlineData("::ffff:203.0.113.7", false)]
        public void IsInLocalNetwork_NothingConfigured_FindsTheHome(string address, bool expected)
            => Assert.Equal(expected, Create(Home).IsInLocalNetwork(IPAddress.Parse(address)));

        [Theory]
        [InlineData(Home, false)]
        [InlineData(Home + "|100.100.3.4/32,5,tailscale0", true)]
        [InlineData(Home + "|100.100.3.4/32,5,Tailscale", true)]
        public void IsInLocalNetwork_DeviceOfTailscale_IsOfTheHomeIfTheServerHasIt(string interfaces, bool expected)
            => Assert.Equal(expected, Create(interfaces).IsInLocalNetwork(IPAddress.Parse("100.90.1.2")));

        [Theory]
        [InlineData(Home, null)]
        [InlineData("127.0.0.1/8,1,lo|100.70.0.9/10,2,eth0|169.254.3.4/16,3,eth1", null)]
        [InlineData("10.0.0.5/8,2,eth0|203.0.113.9/24,3,eth1", "203.0.113.9")]
        public void GetPublicAddress_GivesTheAddressOfTheInternetOnly(string interfaces, string? expected)
            => Assert.Equal(expected, Create(interfaces).GetPublicAddress()?.ToString());

        [Fact]
        public void IsInLocalNetwork_SingleAddressReportedByTheSystem_CoversTheLink()
            => Assert.True(Create("192.168.1.20/24,2,eth0|2001:db8:1:2::20/128,2,eth0").IsInLocalNetwork(IPAddress.Parse("2001:db8:1:2::99")));

        [Fact]
        public void IsInLocalNetwork_ServerWithPublicAddressesOnly_TrustsNoNeighbour()
        {
            var topology = Create("203.0.113.20/24,2,eth0|2001:db8:1:2::20/64,2,eth0|10.8.0.1/24,3,wg0");

            Assert.False(topology.IsInLocalNetwork(IPAddress.Parse("203.0.113.99")));
            Assert.False(topology.IsInLocalNetwork(IPAddress.Parse("2001:db8:1:2::99")));
        }

        [Theory]
        [InlineData(false, "192.168.1.30", true)]
        [InlineData(false, "79.2.3.4", false)]
        [InlineData(true, "192.168.1.30", true)]
        [InlineData(true, "79.2.3.4", true)]
        public void IsAccessAllowed_RefusesTheOutsideUntilItIsOn(bool enableRemoteAccess, string address, bool expected)
        {
            var configuration = new NetworkConfiguration { EnableRemoteAccess = enableRemoteAccess };
            var topology = NetworkTopology.Create(configuration, new MockNetworkInterfaceSource(Home).GetInterfaces(), NullLogger.Instance);

            Assert.Equal(expected, topology.IsAccessAllowed(IPAddress.Parse(address)));
        }

        [Fact]
        public void EnableRemoteAccess_IsOffByDefault()
            => Assert.False(new NetworkConfiguration().EnableRemoteAccess);

        [Theory]
        [InlineData("127.0.0.1", "127.0.0.1")]
        [InlineData("::1", "[::1]")]
        [InlineData("::ffff:192.168.1.30", "192.168.1.20")]
        [InlineData("192.168.1.30", "192.168.1.20")]
        [InlineData("fe80::99", "192.168.1.20")]
        [InlineData("2001:db8:1:2::99", "192.168.1.20")]
        public void GetServerAddress_DeviceAtHome_GetsTheAddressThatEveryDeviceKnows(string device, string expected)
            => Assert.Equal(expected, Create(Home).GetServerAddress(IPAddress.Parse(device)));

        [Theory]
        [InlineData("192.168.1.208/24,1,eth0|10.0.0.1/24,2,eth1", "10.0.0.9", "10.0.0.1")] // The link of the device.
        [InlineData("192.168.1.208/24,1,eth0|10.0.0.1/24,2,eth1", "192.168.1.9", "192.168.1.208")]
        [InlineData("10.0.0.1/8,1,eth0|10.1.0.1/16,2,eth1", "10.1.0.9", "10.1.0.1")] // The narrowest subnet.
        [InlineData("192.168.1.208/24,1,eth0|203.0.113.20/24,2,eth1", "8.8.8.8", "203.0.113.20")] // Outside.
        [InlineData("192.168.1.208/24,1,eth0|203.0.113.20/24,2,eth1", "172.16.0.9", "192.168.1.208")] // Another subnet of the home.
        [InlineData("192.168.1.208/24,1,eth0", "8.8.8.8", "192.168.1.208")] // Behind a router.
        [InlineData("fd12::20/64,1,eth0", "fd12::9", "[fd12::20]")]
        [InlineData("169.254.3.4/16,1,eth0|fe80::20/64,1,eth0", "192.168.1.9", "127.0.0.1")] // No address yet.
        public void GetServerAddress_SeveralAddresses_PicksTheClosest(string interfaces, string device, string expected)
            => Assert.Equal(expected, Create(interfaces).GetServerAddress(IPAddress.Parse(device)));

        [Fact]
        public void Create_LeavesOutTheLinksOfContainersAndRepeatedAddresses()
        {
            var topology = Create("192.168.1.20/24,2,eth0|192.168.1.20/24,3,br0|172.17.0.1/16,4,veth12ab|192.168.2.20/24,5,vEthernet (Home)|203.0.113.20/24,1,eth1");

            Assert.Equal(["192.168.1.20", "192.168.2.20", "203.0.113.20"], topology.Interfaces.Select(x => x.Address.ToString()));
            Assert.Equal(["192.168.1.20", "192.168.2.20"], topology.GetInternalBindAddresses().Select(x => x.Address.ToString()));
        }

        private static NetworkTopology Create(string interfaces, string? subnets = null)
            => NetworkTopology.Create(
                new NetworkConfiguration { LocalNetworkSubnets = subnets?.Split(',') ?? [] },
                new MockNetworkInterfaceSource(interfaces).GetInterfaces(),
                NullLogger.Instance);
    }
}
