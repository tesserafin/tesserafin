using System;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Server.Core.Devices;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Devices;

public sealed class DeviceIdTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("tesserafin-device-").FullName;
    private readonly string _file;

    public DeviceIdTests()
    {
        _file = Path.Combine(_root, "device.txt");
    }

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void Value_IsKeptAcrossRestarts()
    {
        var first = CreateId().Value;

        Assert.True(Guid.TryParse(first, out _));
        Assert.Equal(first, CreateId().Value);
    }

    [Fact]
    public void Value_WhenTheFileCannotBeRead_IsNotReplaced()
    {
        // Reading a directory fails for every user, where a file without permissions is read by root.
        Directory.CreateDirectory(_file);

        Assert.ThrowsAny<Exception>(() => CreateId().Value);

        Assert.Equal([_file], Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public void Value_WhenTheFileHoldsNoId_IsCreated()
    {
        File.WriteAllText(_file, string.Empty);

        var id = CreateId().Value;

        Assert.Equal(id, File.ReadAllText(_file));
    }

    private DeviceId CreateId()
        => new(Mock.Of<IApplicationPaths>(p => p.DataPath == _root), NullLogger<DeviceId>.Instance);
}
