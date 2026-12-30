using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Common.Net;
using Tesserafin.Networking.Manager;
using Xunit;
using IConfigurationManager = Tesserafin.Common.Configuration.IConfigurationManager;

namespace Tesserafin.Networking.Tests
{
    public class NetworkManagerTests
    {
        private const string Interfaces = "192.168.1.208/24,1,eth0|10.0.0.1/24,2,eth1";

        [Fact]
        public void ConfigurationUpdate_PublishesANewTopologyInstance()
        {
            var configManager = new Mock<IConfigurationManager>();
            using var nm = CreateManager(configManager, new NetworkConfiguration { LocalNetworkSubnets = ["192.168.1.0/24"] });
            var before = nm.Topology;
            Assert.False(nm.IsInLocalNetwork(IPAddress.Parse("10.0.0.5")));

            Save(configManager, new NetworkConfiguration { LocalNetworkSubnets = ["10.0.0.0/24"] });

            Assert.NotSame(before, nm.Topology);
            Assert.True(nm.IsInLocalNetwork(IPAddress.Parse("10.0.0.5")));
            Assert.False(nm.IsInLocalNetwork(IPAddress.Parse("192.168.1.5")));

            // The superseded topology keeps answering from its own configuration.
            Assert.True(before.IsInLocalNetwork(IPAddress.Parse("192.168.1.5")));
        }

        [Fact]
        public void ConfigurationUpdate_DelayedNotification_UsesCurrentConfiguration()
        {
            var outside = IPAddress.Parse("79.2.3.4");
            var original = new NetworkConfiguration { EnableRemoteAccess = true };
            var configManager = new Mock<IConfigurationManager>();
            using var nm = CreateManager(configManager, original);
            Assert.True(nm.IsAccessAllowed(outside));

            Save(configManager, new NetworkConfiguration());
            configManager.Raise(x => x.NamedConfigurationUpdated += null, new ConfigurationUpdateEventArgs(NetworkConfigurationStore.StoreKey, original));

            Assert.False(nm.IsAccessAllowed(outside));
        }

        [Theory]
        [InlineData("192.168.1.30", true)]
        [InlineData("192.168.1.30/32", true)]
        [InlineData("127.0.0.1", true)]
        [InlineData("8.8.8.8", false)]
        [InlineData("", false)]
        public void IsInLocalNetwork_ReadsAnAddress(string address, bool expected)
        {
            using var nm = CreateManager(new Mock<IConfigurationManager>(), new NetworkConfiguration());

            Assert.Equal(expected, nm.IsInLocalNetwork(address));
        }

        private static NetworkManager CreateManager(Mock<IConfigurationManager> configManager, NetworkConfiguration configuration)
        {
            configManager.Setup(x => x.GetConfiguration(NetworkConfigurationStore.StoreKey)).Returns(configuration);
            return new NetworkManager(configManager.Object, new ConfigurationBuilder().Build(), new MockNetworkInterfaceSource(Interfaces), NullLogger<NetworkManager>.Instance);
        }

        private static void Save(Mock<IConfigurationManager> configManager, NetworkConfiguration configuration)
        {
            configManager.Setup(x => x.GetConfiguration(NetworkConfigurationStore.StoreKey)).Returns(configuration);
            configManager.Raise(x => x.NamedConfigurationUpdated += null, new ConfigurationUpdateEventArgs(NetworkConfigurationStore.StoreKey, configuration));
        }
    }
}
