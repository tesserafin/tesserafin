using System.Collections.Generic;
using System.Linq;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Tesserafin.Server.Extensions;
using Xunit;

namespace Tesserafin.Server.Tests
{
    public class ParseNetworkTests
    {
        private static readonly Comparer<IPAddress> _byText = Comparer<IPAddress>.Create((a, b) => string.CompareOrdinal(a.ToString(), b.ToString()));

        public static TheoryData<string[], IPAddress[], IPNetwork[]> TestNetworks_TestData()
            => new()
            {
                { ["192.168.t", "127.0.0.1", "::1", "1234.1232.12.1234"], [IPAddress.Loopback, IPAddress.IPv6Loopback], [] },
                { ["::1"], [IPAddress.IPv6Loopback], [] },
                { ["10.0.0.0/8", "fd12::/64"], [], [IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("fd12::/64")] },
                { [], [], [] }
            };

        [Theory]
        [MemberData(nameof(TestNetworks_TestData))]
        public void TestNetworks(string[] hostList, IPAddress[] knownProxies, IPNetwork[] knownNetworks)
        {
            var options = Read(hostList);

            Assert.Equal(knownProxies.Order(_byText), options.KnownProxies.Order(_byText));
            Assert.Equal(knownNetworks, options.KnownIPNetworks);
        }

        [Fact]
        public void AHostName_GivesItsAddressesInBothFamilies()
            => Assert.Equal(
                Dns.GetHostAddresses("localhost").Distinct().Order(_byText),
                Read("localhost").KnownProxies.Order(_byText));

        private static ForwardedHeadersOptions Read(params string[] hostList)
        {
            // ::1 and 127.0.0.1 are there by default.
            var options = new ForwardedHeadersOptions();
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            ApiServiceCollectionExtensions.AddProxyAddresses(hostList, options);
            return options;
        }
    }
}
