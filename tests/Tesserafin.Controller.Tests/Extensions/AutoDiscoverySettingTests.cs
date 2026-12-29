using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Tesserafin.Common.Net;
using Xunit;
using ConfigurationExtensions = Tesserafin.Controller.Extensions.ConfigurationExtensions;

namespace Tesserafin.Controller.Tests.Extensions;

public class AutoDiscoverySettingTests
{
    [Theory]
    [InlineData(null, true, true)]
    [InlineData(null, false, false)]
    [InlineData("false", true, false)]
    [InlineData("true", false, true)]
    public void TheValueGivenAtTheStart_WinsOverTheDashboard(string? start, bool dashboard, bool expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ConfigurationExtensions.AutoDiscoveryKey] = start })
            .Build();

        Assert.Equal(expected, ConfigurationExtensions.IsAutoDiscoveryEnabled(configuration, new NetworkConfiguration { AutoDiscovery = dashboard }));
    }
}
