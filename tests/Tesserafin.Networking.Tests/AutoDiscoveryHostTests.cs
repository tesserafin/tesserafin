using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Net;
using Tesserafin.Controller;
using Xunit;
using IConfigurationManager = Tesserafin.Common.Configuration.IConfigurationManager;

namespace Tesserafin.Networking.Tests;

public class AutoDiscoveryHostTests
{
    [Theory]
    [InlineData("192.168.1.30", true)]
    [InlineData("203.0.113.7", false)]
    public void Describe_AnswersTheHomeNetworkOnly(string asker, bool isAnswered)
    {
        var address = IPAddress.Parse(asker);
        var network = new Mock<INetworkManager>();
        network.Setup(n => n.IsInLocalNetwork(IPAddress.Parse("192.168.1.30"))).Returns(true);
        var appHost = new Mock<IServerApplicationHost>();
        appHost.Setup(a => a.GetSmartApiUrl(address)).Returns("http://192.168.1.20:8096");
        appHost.Setup(a => a.SystemId).Returns("id");
        appHost.Setup(a => a.FriendlyName).Returns("Home");
        using var host = new AutoDiscoveryHost(NullLogger<AutoDiscoveryHost>.Instance, appHost.Object, network.Object, Mock.Of<IConfigurationManager>(), Mock.Of<IConfiguration>());

        Assert.Equal(isAnswered, host.Describe(address) is not null);
    }
}
