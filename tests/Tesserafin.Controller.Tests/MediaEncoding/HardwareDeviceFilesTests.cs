using System;
using System.IO;
using Tesserafin.Controller.MediaEncoding;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public sealed class HardwareDeviceFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("device-files-").FullName;

    public void Dispose()
        => Directory.Delete(_root, true);

    [Fact]
    public void AMachineWithNothing_HasNothing()
    {
        Assert.False(HardwareDeviceFiles.HasNvidia(_root));
        Assert.False(HardwareDeviceFiles.HasVideoNode(_root));
    }

    [Theory]
    [InlineData("dev/nvidiactl", "", true)]
    [InlineData("dev/dxg", "", true)]
    [InlineData("sys/bus/pci/devices/0000:01:00.0/vendor", "0x10de\n", true)]
    [InlineData("sys/bus/pci/devices/0000:01:00.0/vendor", "0x1002\n", false)]
    [InlineData("dev/dri/renderD128", "", false)]
    public void Nvidia_IsToldFromItsFiles(string file, string content, bool expected)
    {
        Add(file, content);

        Assert.Equal(expected, HardwareDeviceFiles.HasNvidia(_root));
    }

    [Fact]
    public void AVideoNode_IsFound()
    {
        Add("dev/video11", string.Empty);

        Assert.True(HardwareDeviceFiles.HasVideoNode(_root));
    }

    [Fact]
    public void ACardThatCannotBeRead_DoesNotHideTheNvidiaOne()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            Assert.Skip("Only an ordinary Unix user is refused a file.");
            return;
        }

        foreach (var slot in new[] { "0000:00:01.0", "0000:09:00.0" })
        {
            Add($"sys/bus/pci/devices/{slot}/vendor", "0x1002\n");
            File.SetUnixFileMode(Path.Combine(_root, $"sys/bus/pci/devices/{slot}/vendor"), UnixFileMode.None);
        }

        Add("sys/bus/pci/devices/0000:05:00.0/vendor", "0x10de\n");

        Assert.True(HardwareDeviceFiles.HasNvidia(_root));
    }

    private void Add(string file, string content)
    {
        var path = Path.Combine(_root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
