using System;
using System.Collections.Immutable;
using System.IO;
using System.Runtime.InteropServices;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// The priority-ordered list of hardware acceleration backends <see cref="HardwareSelectionPlanner"/>
/// considers for auto-selection.
/// </summary>
/// <remarks>
/// Priority order (dedicated encode silicon before generic/software-adjacent paths): NVENC, QSV,
/// AMF, VAAPI, VideoToolbox, RKMPP, V4L2M2M. This is a reasonable default, not a measured ranking - no
/// throughput/quality comparison was run, since only one of these backends has hardware available
/// to measure in this environment. It can only ever select a candidate ahead of a better one if
/// both pass a real trial encode, which bounds how wrong a bad ordering could be.
///
/// Verification status of each candidate's trial-encode arguments:
/// - VAAPI: real syntax, confirmed working against actual AMD hardware (see
///   <c>VaapiHardwareProbeTests</c>), including the 320x240 minimum-size fix found by running it.
/// - QSV on Linux shares device initialization with playback. The trial requires an existing
///   render node. Playback can also ask FFmpeg to select an Intel device when no node is set.
/// - NVENC, AMF, VideoToolbox, RKMPP and V4L2M2M use minimal trial commands. They still
///   require validation on physical devices. Per
///   <see cref="HardwareSelectionPlanner"/>'s invariant, a wrong guess here just means that backend
///   is never selected - it cannot select a broken one.
///
/// A candidate is applicable only when its hardware is there: on Linux the build has the encoders of
/// hardware the machine does not have, and a trial that cannot work would tell the administrator that
/// their hardware failed.
/// </remarks>
public static class HardwareBackendCatalog
{
    /// <summary>
    /// Gets the candidates in priority order, most preferred first.
    /// </summary>
    public static ImmutableArray<HardwareBackendCandidate> CandidatesInPriorityOrder { get; } =
    [
        new(
            HardwareAccelerationType.nvenc,
            (options, caps) => !OperatingSystem.IsMacOS() && caps.SupportsEncoder("h264_nvenc") && (OperatingSystem.IsWindows() || HardwareDeviceFiles.HasNvidia()),
            _ => Trial("h264_nvenc", new HardwareDevicePlan.Cuda())),
        new(
            HardwareAccelerationType.qsv,
            (options, caps) => OperatingSystem.IsLinux() && caps.SupportsEncoder("h264_qsv") && HardwareInputPlanner.QsvRenderNode(options) is not null,
            options => HardwareInputPlanner.QsvRenderNode(options) is { } node
                ? Trial("h264_qsv", new HardwareDevicePlan.QsvLinux(node, false, false), "format=nv12,hwupload=derive_device=qsv")
                : null),
        new(
            HardwareAccelerationType.amf,
            (options, caps) => OperatingSystem.IsWindows() && caps.SupportsEncoder("h264_amf"),
            _ => Trial("h264_amf", new HardwareDevicePlan.Amf(false))),
        new(
            HardwareAccelerationType.vaapi,
            (options, caps) => OperatingSystem.IsLinux() && caps.SupportsHwaccel("vaapi") && !string.IsNullOrEmpty(options.VaapiDevice) && File.Exists(options.VaapiDevice),
            options => Trial("h264_vaapi", new HardwareDevicePlan.Vaapi(options.VaapiDevice, HardwareDevicePlan.VaapiDriver.Other, false), "format=nv12,hwupload")),
        new(
            HardwareAccelerationType.videotoolbox,
            (options, caps) => OperatingSystem.IsMacOS() && caps.SupportsEncoder("h264_videotoolbox"),
            _ => Trial("h264_videotoolbox", new HardwareDevicePlan.VideoToolbox())),
        new(
            HardwareAccelerationType.rkmpp,
            (options, caps) => OperatingSystem.IsLinux()
                && (RuntimeInformation.ProcessArchitecture == Architecture.Arm || RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
                && caps.SupportsEncoder("h264_rkmpp"),
            _ => Trial("h264_rkmpp", new HardwareDevicePlan.Rkmpp(false))),
        new(
            HardwareAccelerationType.v4l2m2m,
            (options, caps) => OperatingSystem.IsLinux()
                && RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.X86)
                && caps.SupportsEncoder("h264_v4l2m2m")
                && HardwareDeviceFiles.HasVideoNode(),
            _ => Trial("h264_v4l2m2m")),
    ];

    private static string Trial(string encoder, HardwareDevicePlan? device = null, string? upload = null)
    {
        var initialization = device is null ? string.Empty : " " + HardwareDeviceRenderer.RenderInitialization(device);
        var filters = upload is null ? string.Empty : " -vf " + upload;
        return $"-hide_banner{initialization} -f lavfi -i testsrc=duration=1:size=320x240:rate=10{filters} -c:v {encoder} -f null -";
    }
}
