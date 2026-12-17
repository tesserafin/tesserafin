using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Serializes device creation, filter selection and decoder options in dependency order.</summary>
internal static class HardwareDeviceRenderer
{
    internal static FfmpegArguments Render(HardwareDevicePlan plan, HardwareDecoderPlan decoder)
        => Render(plan, decoder, initializationOnly: false);

    // The trial supplies its own synthetic input and upload filter.
    internal static string RenderInitialization(HardwareDevicePlan plan)
        => Render(plan, default, initializationOnly: true).ArgumentLine;

    private static FfmpegArguments Render(HardwareDevicePlan plan, HardwareDecoderPlan decoder, bool initializationOnly)
    {
        var args = new StringBuilder();
        var environment = ImmutableDictionary<string, string>.Empty;
        string? filter = null;
        switch (plan)
        {
            case HardwareDevicePlan.Vaapi va:
                if (va.Driver == HardwareDevicePlan.VaapiDriver.IntelI965)
                {
                    // i965 has lower priority than iHD in libva. Limit the override to this child.
                    environment = environment.Add("LIBVA_DRIVER_NAME", "i965").Add("LIBVA_DRIVER_NAME_REEFIN", "i965");
                }
                else if (va.Driver == HardwareDevicePlan.VaapiDriver.Amd)
                {
                    environment = environment.Add("AMD_DEBUG", "noefc");
                }

                filter = AppendVaapi(args, va);
                break;
            case HardwareDevicePlan.AmdVulkan amd:
                environment = environment.Add("AMD_DEBUG", "noefc");
                args.Append("-init_hw_device drm=dr:").Append(amd.RenderNode)
                    .Append(" -init_hw_device vaapi=va@dr -init_hw_device vulkan=vk@dr");
                filter = "vk";
                break;
            case HardwareDevicePlan.QsvLinux linux:
                args.Append(QsvLinuxDevices(linux.RenderNode, linux.VendorIdSupported));
                filter = AppendQsvFilters(args, "va", linux.OpenCl, decoder.IsSoftware);
                break;
            case HardwareDevicePlan.QsvWindows windows:
                args.Append("-init_hw_device d3d11va=dx11:")
                    .Append(windows.Adapter?.ToString(CultureInfo.InvariantCulture) ?? ",vendor=0x8086")
                    .Append(" -init_hw_device qsv=qs@dx11");
                filter = AppendQsvFilters(args, "dx11", windows.OpenCl, decoder.IsSoftware);
                break;
            case HardwareDevicePlan.Cuda:
                args.Append("-init_hw_device cuda=cu:0");
                filter = "cu";
                break;
            case HardwareDevicePlan.Amf amf:
                args.Append("-init_hw_device d3d11va=dx11:,vendor=0x1002");
                if (amf.OpenCl)
                {
                    args.Append(" -init_hw_device opencl=ocl@dx11");
                    filter = "ocl";
                }

                break;
            case HardwareDevicePlan.VideoToolbox:
                args.Append("-init_hw_device videotoolbox=vt");
                break;
            case HardwareDevicePlan.Rkmpp rk:
                args.Append("-init_hw_device rkmpp=rk");
                if (rk.OpenCl)
                {
                    args.Append(" -init_hw_device opencl=ocl@rk");
                    filter = "ocl";
                }

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(plan));
        }

        if (initializationOnly)
        {
            return new FfmpegArguments(args.ToString(), environment);
        }

        if (filter is not null)
        {
            args.Append(" -filter_hw_device ").Append(filter);
        }

        args.Append(HardwareDecoderRenderer.Render(decoder));
        return new FfmpegArguments(args.ToString(), environment);
    }

    private static string QsvLinuxDevices(string? renderNode, bool vendorIdSupported)
    {
        var target = renderNode ?? (vendorIdSupported ? ",vendor_id=0x8086" : ",kernel_driver=i915");
        return $"-init_hw_device vaapi=va:{target},driver=iHD -init_hw_device qsv=qs@va";
    }

    private static string AppendQsvFilters(StringBuilder args, string source, bool openCl, bool softwareInput)
    {
        if (openCl)
        {
            args.Append(" -init_hw_device opencl=ocl@").Append(source);
        }

        return openCl && softwareInput ? "ocl" : "qs";
    }

    private static string? AppendVaapi(StringBuilder args, HardwareDevicePlan.Vaapi plan)
    {
        // Even an unidentified driver needs an explicit device for hwupload (#563).
        args.Append("-init_hw_device vaapi=va");
        var intel = plan.Driver is HardwareDevicePlan.VaapiDriver.IntelIhd or HardwareDevicePlan.VaapiDriver.IntelI965;
        if (plan.RenderNode is not null || intel)
        {
            args.Append(':').Append(plan.RenderNode);
        }

        if (intel)
        {
            args.Append(plan.Driver == HardwareDevicePlan.VaapiDriver.IntelIhd ? ",driver=iHD" : ",driver=i965");
        }

        if (!plan.OpenCl)
        {
            return intel ? null : "va";
        }

        args.Append(plan.Driver switch
        {
            HardwareDevicePlan.VaapiDriver.IntelIhd or HardwareDevicePlan.VaapiDriver.IntelI965 => " -init_hw_device opencl=ocl@va",
            HardwareDevicePlan.VaapiDriver.Amd => " -init_hw_device opencl=ocl:.0,device_vendor=\"Advanced Micro Devices\"",
            _ => " -init_hw_device opencl=ocl:0.0"
        });
        return "ocl";
    }
}
