using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Xunit;
using ConfigurationExtensions = Tesserafin.Controller.Extensions.ConfigurationExtensions;

namespace Tesserafin.Controller.Tests.Extensions;

public class AutoDiscoverySettingTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    public void Discovery_IsOnUnlessTheStartTurnsItOff(string? start, bool expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ConfigurationExtensions.AutoDiscoveryKey] = start })
            .Build();

        Assert.Equal(expected, ConfigurationExtensions.IsAutoDiscoveryEnabled(configuration));
    }
}
