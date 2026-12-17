namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Device initialization inputs resolved before formatting the FFmpeg command.</summary>
internal abstract record HardwareDevicePlan
{
    internal enum VaapiDriver
    {
        Other,
        IntelIhd,
        IntelI965,
        Amd
    }

    internal sealed record Vaapi(string? RenderNode, VaapiDriver Driver, bool OpenCl) : HardwareDevicePlan;

    internal sealed record AmdVulkan(string RenderNode) : HardwareDevicePlan;

    internal sealed record QsvLinux(string? RenderNode, bool VendorIdSupported, bool OpenCl) : HardwareDevicePlan;

    internal sealed record QsvWindows(int? Adapter, bool OpenCl) : HardwareDevicePlan;

    internal sealed record Amf(bool OpenCl) : HardwareDevicePlan;

    internal sealed record Rkmpp(bool OpenCl) : HardwareDevicePlan;

    internal sealed record Cuda : HardwareDevicePlan;

    internal sealed record VideoToolbox : HardwareDevicePlan;
}
