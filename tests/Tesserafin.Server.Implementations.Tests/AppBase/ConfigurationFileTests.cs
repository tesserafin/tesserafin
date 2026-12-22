using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Tesserafin.Common.Net;
using Tesserafin.Server.Core;
using Tesserafin.Server.Core.Branding;
using Tesserafin.Server.Core.Configuration;
using Tesserafin.Server.Core.Serialization;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.AppBase;

/// <summary>
/// A configuration file that exists but cannot be read is the operator's data, not a missing file.
/// </summary>
public sealed class ConfigurationFileTests : IDisposable
{
    private const string Damaged = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<ServerConfiguration>\n  <IsStartupWizardCompleted>true</IsStartup";

    private readonly string _root = Directory.CreateTempSubdirectory("tesserafin-configuration-").FullName;
    private readonly ServerApplicationPaths _paths;

    public ConfigurationFileTests()
    {
        _paths = new ServerApplicationPaths(
            Path.Combine(_root, "data"),
            Path.Combine(_root, "log"),
            Path.Combine(_root, "config"),
            Path.Combine(_root, "cache"),
            Path.Combine(_root, "web"));
        Directory.CreateDirectory(_paths.ConfigurationDirectoryPath);
    }

    public void Dispose() => Directory.Delete(_root, true);

    [Theory]
    [InlineData(Damaged)]
    [InlineData("")]
    public void SystemConfiguration_Damaged_IsRefusedAndLeftAlone(string content)
    {
        File.WriteAllText(_paths.SystemConfigurationFilePath, content);

        var exception = Assert.Throws<InvalidDataException>(CreateManager);

        Assert.Contains(_paths.SystemConfigurationFilePath, exception.Message, StringComparison.Ordinal);
        Assert.Equal(content, File.ReadAllText(_paths.SystemConfigurationFilePath));
    }

    [Fact]
    public void SystemConfiguration_Missing_IsCreatedWithDefaults()
    {
        var manager = CreateManager();

        Assert.False(manager.Configuration.IsStartupWizardCompleted);
        Assert.True(File.Exists(_paths.SystemConfigurationFilePath));
    }

    [Fact]
    public void SystemConfiguration_Saved_IsReadBack()
    {
        var manager = CreateManager();
        manager.Configuration.IsStartupWizardCompleted = true;
        manager.SaveConfiguration();

        Assert.True(CreateManager().Configuration.IsStartupWizardCompleted);
        Assert.Equal(["system.xml"], FileNames(_paths.ConfigurationDirectoryPath));
    }

    [Fact]
    public void NamedConfiguration_Damaged_IsRefusedAndLeftAlone()
    {
        var path = Path.Combine(_paths.ConfigurationDirectoryPath, "network.xml");
        File.WriteAllText(path, Damaged);
        var manager = CreateManager();
        manager.RegisterConfiguration<NetworkConfigurationFactory>();

        var exception = Assert.Throws<InvalidDataException>(manager.GetNetworkConfiguration);

        Assert.Contains(path, exception.Message, StringComparison.Ordinal);
        Assert.Equal(Damaged, File.ReadAllText(path));
    }

    [Fact]
    public void NamedConfiguration_Damaged_IsReportedAtStartup()
    {
        File.WriteAllText(Path.Combine(_paths.ConfigurationDirectoryPath, "branding.xml"), Damaged);
        var manager = CreateManager();

        Assert.Throws<InvalidDataException>(() => manager.AddParts([new NetworkConfigurationFactory(), new BrandingConfigurationFactory()]));
    }

    [Fact]
    public void NamedConfiguration_Missing_IsTheDefaultOne()
    {
        var manager = CreateManager();

        manager.AddParts([new NetworkConfigurationFactory()]);

        Assert.Equal(NetworkConfiguration.DefaultHttpPort, manager.GetNetworkConfiguration().InternalHttpPort);
    }

    [Fact]
    public void SerializeToFile_WhenSerializationFails_KeepsThePreviousFile()
    {
        var path = Path.Combine(_root, "document.xml");
        File.WriteAllText(path, "previous");

        // The XML serializer refuses dictionaries.
        Assert.ThrowsAny<Exception>(() => new MyXmlSerializer().SerializeToFile(new Dictionary<string, string>(), path));

        Assert.Equal("previous", File.ReadAllText(path));
        Assert.DoesNotContain(FileNames(_root), name => name!.EndsWith(".tmp", StringComparison.Ordinal));
    }

    private static string?[] FileNames(string directory)
        => Array.ConvertAll(Directory.GetFiles(directory), Path.GetFileName);

    private ServerConfigurationManager CreateManager()
        => new(_paths, NullLoggerFactory.Instance, new MyXmlSerializer());
}
