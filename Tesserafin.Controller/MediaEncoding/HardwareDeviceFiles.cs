using System;
using System.IO;
using System.Linq;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// Tells from its files which hardware a Unix machine has, or was given when it is a container.
/// </summary>
internal static class HardwareDeviceFiles
{
    private const string NvidiaVendor = "0x10de";

    /// <summary>
    /// Whether there is an NVIDIA chip: its device, the one of WSL, or a card on the PCI bus. The first
    /// is missing until the driver is first used, which the trial encode does.
    /// </summary>
    /// <param name="root">The root of the file system.</param>
    /// <returns><c>true</c> if there is one.</returns>
    public static bool HasNvidia(string root = "/")
        => File.Exists(Path.Combine(root, "dev/nvidiactl"))
            || File.Exists(Path.Combine(root, "dev/dxg"))
            || Any(Path.Combine(root, "sys/bus/pci/devices"), "*", device => IsNvidia(Path.Combine(device, "vendor")));

    /// <summary>
    /// Whether there is a video node, through which the encoder of a system on a chip is reached.
    /// </summary>
    /// <param name="root">The root of the file system.</param>
    /// <returns><c>true</c> if there is one.</returns>
    public static bool HasVideoNode(string root = "/")
        => Any(Path.Combine(root, "dev"), "video*", _ => true);

    // One card that cannot be read does not hide the others.
    private static bool IsNvidia(string vendorFile)
    {
        try
        {
            return File.Exists(vendorFile) && File.ReadAllText(vendorFile).AsSpan().Trim().SequenceEqual(NvidiaVendor);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool Any(string folder, string pattern, Func<string, bool> condition)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(folder, pattern).Any(condition);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
