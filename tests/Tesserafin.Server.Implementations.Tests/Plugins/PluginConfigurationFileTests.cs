using System;
using System.IO;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Common.Plugins;
using Tesserafin.Providers.Plugins.MusicBrainz.Configuration;
using Tesserafin.Server.Core.Serialization;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Plugins;

public sealed class PluginConfigurationFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("tesserafin-plugin-").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void Configuration_Missing_IsCreatedThenReadBack()
    {
        CreatePlugin().Configuration.Server = "https://example.org";
        var plugin = CreatePlugin();
        plugin.Configuration.Server = "https://example.net";
        plugin.SaveConfiguration();

        Assert.Equal("https://example.net", CreatePlugin().Configuration.Server);
    }

    [Fact]
    public void Configuration_Damaged_IsKeptAside()
    {
        const string Damaged = "<PluginConfiguration><Server>https://exam";
        var path = CreatePlugin().ConfigurationFilePath;
        File.WriteAllText(path, Damaged);

        Assert.Equal(PluginConfiguration.DefaultServer, CreatePlugin().Configuration.Server);

        Assert.Equal(Damaged, File.ReadAllText(path + ".damaged"));
    }

    [Fact]
    public void Configuration_ThatCannotBeRead_IsNotReplaced()
    {
        var path = Directory.CreateDirectory(CreatePlugin().ConfigurationFilePath).FullName;

        Assert.ThrowsAny<Exception>(() => CreatePlugin().Configuration);

        Assert.Equal([path], Directory.GetFileSystemEntries(_root));
    }

    private PluginUnderTest CreatePlugin()
        => new(Mock.Of<IApplicationPaths>(p => p.PluginsPath == _root && p.PluginConfigurationsPath == _root));

    private sealed class PluginUnderTest(IApplicationPaths paths) : BasePlugin<PluginConfiguration>(paths, new MyXmlSerializer())
    {
        public override string Name => "Plugin under test";
    }
}
