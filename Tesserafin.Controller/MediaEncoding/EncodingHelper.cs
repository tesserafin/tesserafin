#nullable disable

#pragma warning disable CS1591
// We need lowercase normalized string for ffmpeg
#pragma warning disable CA1308

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Extensions.Configuration;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.Extensions;
using Tesserafin.Controller.IO;
using Tesserafin.Controller.MediaEncoding.Amf;
using Tesserafin.Controller.MediaEncoding.Filters;
using Tesserafin.Controller.MediaEncoding.Nvidia;
using Tesserafin.Controller.MediaEncoding.Qsv;
using Tesserafin.Controller.MediaEncoding.Rkmpp;
using Tesserafin.Controller.MediaEncoding.Software;
using Tesserafin.Controller.MediaEncoding.Vaapi;
using Tesserafin.Controller.MediaEncoding.VideoToolbox;
using Tesserafin.Data;
using Tesserafin.Data.Enums;
using Tesserafin.Extensions;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dlna;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Model.MediaInfo;
using Tesserafin.Model.Session;
using IConfigurationManager = Tesserafin.Common.Configuration.IConfigurationManager;

namespace Tesserafin.Controller.MediaEncoding
{
    public partial class EncodingHelper
    {
        /// <summary>
        /// The codec validation regex string.
        /// This regular expression matches strings that consist of alphanumeric characters, hyphens,
        /// periods, underscores, commas, and vertical bars, with a length between 0 and 40 characters.
        /// This should matches all common valid codecs.
        /// </summary>
        public const string ContainerValidationRegexStr = @"^[a-zA-Z0-9\-\._,|]{0,40}$";

        /// <summary>
        /// The level validation regex string.
        /// This regular expression matches strings representing a double.
        /// </summary>
        public const string LevelValidationRegexStr = @"-?[0-9]+(?:\.[0-9]+)?";

        private readonly IApplicationPaths _appPaths;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly ISubtitleEncoder _subtitleEncoder;
        private readonly FfmpegInputBuilder _inputs;
        private readonly IPathManager _pathManager;

        // i915 hang was fixed by linux 6.2 (3f882f2)
        private readonly Version _minKerneli915Hang = new Version(5, 18);
        private readonly Version _maxKerneli915Hang = new Version(6, 1, 3);
        private readonly Version _minFixedKernel60i915Hang = new Version(6, 0, 18);
        private readonly Version _minKernelVersionAmdVkFmtModifier = new Version(5, 15);

        private readonly Version _minFFmpegImplicitHwaccel = new Version(6, 0);
        private readonly Version _minFFmpegSvtAv1Params = new Version(5, 1);
        private readonly Version _minFFmpegVaapiH26xEncA53CcSei = new Version(6, 0);
        private readonly Version _minFFmpegWorkingVtHwSurface = new Version(7, 0, 1);
        private readonly Version _minFFmpegAlteredVaVkInterop = new Version(7, 0, 1);
        private readonly Version _minFFmpegQsvVppTonemapOption = new Version(7, 0, 1);
        private readonly Version _minFFmpegQsvVppOutRangeOption = new Version(7, 0, 1);
        private readonly Version _minFFmpegVaapiDeviceVendorId = new Version(7, 0, 1);
        private readonly Version _minFFmpegQsvVppScaleModeOption = new Version(6, 0);
        private readonly Version _minFFmpegRkmppHevcDecDoviRpu = new Version(7, 1, 1);

        private static readonly string[] _videoProfilesH264 =
        [
            "ConstrainedBaseline",
            "Baseline",
            "Extended",
            "Main",
            "High",
            "ProgressiveHigh",
            "ConstrainedHigh",
            "High10"
        ];

        private static readonly string[] _videoProfilesH265 =
        [
            "Main",
            "Main10"
        ];

        private static readonly string[] _videoProfilesAv1 =
        [
            "Main",
            "High",
            "Professional",
        ];

        public EncodingHelper(
            IApplicationPaths appPaths,
            IMediaEncoder mediaEncoder,
            ISubtitleEncoder subtitleEncoder,
            IConfiguration config,
            IConfigurationManager configurationManager,
            IPathManager pathManager)
        {
            _appPaths = appPaths;
            _mediaEncoder = mediaEncoder;
            _subtitleEncoder = subtitleEncoder;
            _inputs = new FfmpegInputBuilder(mediaEncoder, config, configurationManager);
            _pathManager = pathManager;
        }

        /// <summary>
        /// The codec validation regex.
        /// This regular expression matches strings that consist of alphanumeric characters, hyphens,
        /// periods, underscores, commas, and vertical bars, with a length between 0 and 40 characters.
        /// This should matches all common valid codecs.
        /// </summary>
        [GeneratedRegex(ContainerValidationRegexStr)]
        public static partial Regex ContainerValidationRegex();

        /// <summary>
        /// The level validation regex string.
        /// This regular expression matches strings representing a double.
        /// </summary>
        [GeneratedRegex(LevelValidationRegexStr)]
        public static partial Regex LevelValidationRegex();

        [GeneratedRegex(@"\s+")]
        private static partial Regex WhiteSpaceRegex();

        /// <summary>
        /// Resolves the HEVC profile used by both the command and HLS manifest.
        /// Main10 is opt-in and currently supported only by probed software x265.
        /// </summary>
        /// <param name="state">The encoding request.</param>
        /// <param name="videoEncoder">The encoder selected for this attempt.</param>
        /// <returns>The actual HEVC encoder profile.</returns>
        public string GetHevcOutputProfile(EncodingJobInfo state, string videoEncoder)
        {
            var profile = state.GetRequestedProfiles("hevc").FirstOrDefault() ?? string.Empty;
            profile = WhiteSpaceRegex().Replace(profile, string.Empty);
            var maxDepth = state.GetRequestedVideoBitDepth("hevc");
            // The existing DoVi reshaping path produces an 8-bit intermediate;
            // leave it at Main until its entire filter chain is qualified.
            var reshapesDovi = state.VideoStream?.VideoRangeType == VideoRangeType.DOVI;
            return string.Equals(videoEncoder, "libx265", StringComparison.OrdinalIgnoreCase)
                && string.Equals(profile, "main10", StringComparison.OrdinalIgnoreCase)
                && maxDepth is not < 10
                && !reshapesDovi
                && _mediaEncoder is ISoftwareVideoEncoderCapabilities { SupportsHevcMain10: true }
                    ? "main10"
                    : "main";
        }

        private bool IsVaapiSupported(EncodingJobInfo state)
        {
            // vaapi will throw an error with this input
            // [vaapi @ 0x7faed8000960] No VAAPI support for codec mpeg4 profile -99.
            if (string.Equals(state.VideoStream?.Codec, "mpeg4", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return _mediaEncoder.SupportsHwaccel("vaapi");
        }

        private bool IsVaapiFullSupported()
        {
            return _mediaEncoder.SupportsHwaccel("drm")
                   && _mediaEncoder.SupportsHwaccel("vaapi")
                   && _mediaEncoder.SupportsFilter("scale_vaapi")
                   && _mediaEncoder.SupportsFilter("deinterlace_vaapi")
                   && _mediaEncoder.SupportsFilter("tonemap_vaapi")
                   && _mediaEncoder.SupportsFilter("procamp_vaapi")
                   && _mediaEncoder.SupportsFilterWithOption(FilterOptionType.OverlayVaapiFrameSync)
                   && _mediaEncoder.SupportsFilter("transpose_vaapi")
                   && _mediaEncoder.SupportsFilter("hwupload_vaapi");
        }

        private bool IsRkmppFullSupported()
        {
            return _mediaEncoder.SupportsHwaccel("rkmpp")
                   && _mediaEncoder.SupportsFilter("scale_rkrga")
                   && _mediaEncoder.SupportsFilter("vpp_rkrga")
                   && _mediaEncoder.SupportsFilter("overlay_rkrga");
        }

        private bool IsOpenclFullSupported()
        {
            return _mediaEncoder.SupportsHwaccel("opencl")
                   && _mediaEncoder.SupportsFilter("scale_opencl")
                   && _mediaEncoder.SupportsFilterWithOption(FilterOptionType.TonemapOpenclBt2390)
                   && _mediaEncoder.SupportsFilterWithOption(FilterOptionType.OverlayOpenclFrameSync);

            // Let transpose_opencl optional for the time being.
        }

        private bool IsCudaFullSupported()
        {
            return _mediaEncoder.SupportsHwaccel("cuda")
                   && _mediaEncoder.SupportsFilterWithOption(FilterOptionType.ScaleCudaFormat)
                   && _mediaEncoder.SupportsFilter("yadif_cuda")
                   && _mediaEncoder.SupportsFilterWithOption(FilterOptionType.TonemapCudaName)
                   && _mediaEncoder.SupportsFilter("overlay_cuda")
                   && _mediaEncoder.SupportsFilter("hwupload_cuda");

            // Let transpose_cuda optional for the time being.
        }

        private bool IsVulkanFullSupported()
        {
            return _mediaEncoder.SupportsHwaccel("vulkan")
                   && _mediaEncoder.SupportsFilter("libplacebo")
                   && _mediaEncoder.SupportsFilter("scale_vulkan")
                   && _mediaEncoder.SupportsFilterWithOption(FilterOptionType.OverlayVulkanFrameSync)
                   && _mediaEncoder.SupportsFilter("transpose_vulkan")
                   && _mediaEncoder.SupportsFilter("flip_vulkan");
        }

        private bool IsVideoToolboxFullSupported()
        {
            return _mediaEncoder.SupportsHwaccel("videotoolbox")
                && _mediaEncoder.SupportsFilter("yadif_videotoolbox")
                && _mediaEncoder.SupportsFilter("overlay_videotoolbox")
                && _mediaEncoder.SupportsFilter("tonemap_videotoolbox")
                && _mediaEncoder.SupportsFilter("scale_vt");

            // Let transpose_vt optional for the time being.
        }

        private bool IsSwTonemapAvailable(EncodingJobInfo state, EncodingOptions options)
        {
            if (state.VideoStream is null
                || GetVideoColorBitDepth(state) < 10
                || !_mediaEncoder.SupportsFilter("tonemapx"))
            {
                return false;
            }

            return state.VideoStream.VideoRange == VideoRange.HDR;
        }

        private bool IsHwTonemapAvailable(EncodingJobInfo state, EncodingOptions options)
        {
            if (state.VideoStream is null
                || !options.EnableTonemapping
                || GetVideoColorBitDepth(state) < 10)
            {
                return false;
            }

            if (state.VideoStream.VideoRange == VideoRange.HDR
                && state.VideoStream.VideoRangeType == VideoRangeType.DOVI)
            {
                // Only native SW decoder, HW accelerator and hevc_rkmpp decoder can parse dovi rpu.
                var vidDecoder = GetHardwareVideoDecoder(state, options);

                var isRkmppDecoder = vidDecoder.Backend == DecoderBackend.Rkmpp;
                if (isRkmppDecoder
                    && _mediaEncoder.EncoderVersion >= _minFFmpegRkmppHevcDecDoviRpu
                    && string.Equals(state.VideoStream?.Codec, "hevc", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                return vidDecoder.Backend is DecoderBackend.Software or DecoderBackend.Cuda
                    or DecoderBackend.Vaapi or DecoderBackend.D3d11 or DecoderBackend.VideoToolbox;
            }

            // GPU tonemapping supports all HDR RangeTypes
            return state.VideoStream.VideoRange == VideoRange.HDR;
        }

        private bool IsVulkanHwTonemapAvailable(EncodingJobInfo state, EncodingOptions options)
        {
            if (state.VideoStream is null)
            {
                return false;
            }

            // libplacebo has partial Dolby Vision to SDR tonemapping support.
            return options.EnableTonemapping
                   && state.VideoStream.VideoRange == VideoRange.HDR
                   && GetVideoColorBitDepth(state) == 10;
        }

        private bool IsIntelVppTonemapAvailable(EncodingJobInfo state, EncodingOptions options)
        {
            if (state.VideoStream is null
                || !options.EnableVppTonemapping
                || GetVideoColorBitDepth(state) < 10)
            {
                return false;
            }

            // prefer 'tonemap_vaapi' over 'vpp_qsv' on Linux for supporting Gen9/KBLx.
            // 'vpp_qsv' requires VPL, which is only supported on Gen12/TGLx and newer.
            if (OperatingSystem.IsWindows()
                && options.HardwareAccelerationType == HardwareAccelerationType.qsv
                && _mediaEncoder.EncoderVersion < _minFFmpegQsvVppTonemapOption)
            {
                return false;
            }

            return state.VideoStream.VideoRange == VideoRange.HDR
                   && (state.VideoStream.VideoRangeType == VideoRangeType.HDR10
                       || IsHdr10Plus(state.VideoStream)
                       || IsDoviWithHdr10Bl(state.VideoStream));
        }

        private bool IsVideoToolboxTonemapAvailable(EncodingJobInfo state, EncodingOptions options)
        {
            if (state.VideoStream is null
                || !options.EnableVideoToolboxTonemapping
                || GetVideoColorBitDepth(state) < 10)
            {
                return false;
            }

            // Certain DV profile 5 video works in Safari with direct playing, but the VideoToolBox does not produce correct mapping results with transcoding.
            // All other HDR formats working.
            return state.VideoStream.VideoRange == VideoRange.HDR
                   && (state.VideoStream.VideoRangeType == VideoRangeType.HDR10
                       || IsHdr10Plus(state.VideoStream)
                       || IsDoviWithHdr10Bl(state.VideoStream)
                       || state.VideoStream.VideoRangeType == VideoRangeType.HLG);
        }

        private static bool IsDeinterlaceAvailable(EncodingJobInfo state)
        {
            var doDeintH264 = state.DeInterlace("h264", true) || state.DeInterlace("avc", true);
            var doDeintHevc = state.DeInterlace("h265", true) || state.DeInterlace("hevc", true);
            return doDeintH264 || doDeintHevc;
        }

        private bool IsVideoStreamHevcRext(EncodingJobInfo state)
        {
            var videoStream = state.VideoStream;
            if (videoStream is null)
            {
                return false;
            }

            return HardwareDecoderSelector.CanonicalCodec(videoStream.Codec) == "hevc"
                   && (string.Equals(videoStream.Profile, "Rext", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(videoStream.PixelFormat, "yuv420p12le", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(videoStream.PixelFormat, "yuv422p", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(videoStream.PixelFormat, "yuv422p10le", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(videoStream.PixelFormat, "yuv422p12le", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(videoStream.PixelFormat, "yuv444p", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(videoStream.PixelFormat, "yuv444p10le", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(videoStream.PixelFormat, "yuv444p12le", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Gets the name of the output video codec.
        /// </summary>
        /// <param name="state">Encoding state.</param>
        /// <param name="encodingOptions">Encoding options.</param>
        /// <returns>Encoder string.</returns>
        public string GetVideoEncoder(EncodingJobInfo state, EncodingOptions encodingOptions)
            => SelectVideoEncoder(state, encodingOptions).Name;

        internal VideoEncoderSelection SelectVideoEncoder(EncodingJobInfo state, EncodingOptions options, bool allowHardwareEncoding = true)
            => VideoEncoderSelection.Select(state, options, _mediaEncoder, allowHardwareEncoding);

        public static string GetInputFormat(string container)
        {
            if (string.IsNullOrEmpty(container) || !ContainerValidationRegex().IsMatch(container))
            {
                return null;
            }

            container = container.Replace("mkv", "matroska", StringComparison.OrdinalIgnoreCase);

            if (string.Equals(container, "ts", StringComparison.OrdinalIgnoreCase))
            {
                return "mpegts";
            }

            // For these need to find out the ffmpeg names
            if (string.Equals(container, "m2ts", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (string.Equals(container, "wmv", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (string.Equals(container, "mts", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (string.Equals(container, "vob", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (string.Equals(container, "mpg", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (string.Equals(container, "mpeg", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (string.Equals(container, "rec", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (string.Equals(container, "dvr-ms", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (string.Equals(container, "ogm", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (string.Equals(container, "divx", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (string.Equals(container, "tp", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (string.Equals(container, "rmvb", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (string.Equals(container, "rtp", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            // Seeing reported failures here, not sure yet if this is related to specifying input format
            if (string.Equals(container, "m4v", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            // obviously don't do this for strm files
            if (string.Equals(container, "strm", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            // ISO files don't have an ffmpeg format
            if (string.Equals(container, "iso", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return container;
        }

        /// <summary>
        /// Gets decoder from a codec.
        /// </summary>
        /// <param name="codec">Codec to use.</param>
        /// <returns>Decoder string.</returns>
        public string GetDecoderFromCodec(string codec)
        {
            // For these need to find out the ffmpeg names
            if (string.Equals(codec, "mp2", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (string.Equals(codec, "aac_latm", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (string.Equals(codec, "eac3", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (_mediaEncoder.SupportsDecoder(codec))
            {
                return codec;
            }

            return null;
        }

        /// <summary>
        /// Infers the video codec.
        /// </summary>
        /// <param name="url">The URL.</param>
        /// <returns>System.Nullable{VideoCodecs}.</returns>
        public string InferVideoCodec(string url)
        {
            var ext = Path.GetExtension(url.AsSpan());

            if (ext.Equals(".asf", StringComparison.OrdinalIgnoreCase))
            {
                return "wmv";
            }

            if (ext.Equals(".webm", StringComparison.OrdinalIgnoreCase))
            {
                // TODO: this may not always mean VP8, as the codec ages
                return "vp8";
            }

            if (ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase) || ext.Equals(".ogv", StringComparison.OrdinalIgnoreCase))
            {
                return "theora";
            }

            if (ext.Equals(".m3u8", StringComparison.OrdinalIgnoreCase) || ext.Equals(".ts", StringComparison.OrdinalIgnoreCase))
            {
                return "h264";
            }

            return "copy";
        }

        public static int GetVideoProfileScore(string videoCodec, string videoProfile)
        {
            // strip spaces because they may be stripped out on the query string
            string profile = videoProfile.Replace(" ", string.Empty, StringComparison.Ordinal);
            if (string.Equals("h264", videoCodec, StringComparison.OrdinalIgnoreCase))
            {
                return Array.FindIndex(_videoProfilesH264, x => string.Equals(x, profile, StringComparison.OrdinalIgnoreCase));
            }

            if (string.Equals("hevc", videoCodec, StringComparison.OrdinalIgnoreCase))
            {
                return Array.FindIndex(_videoProfilesH265, x => string.Equals(x, profile, StringComparison.OrdinalIgnoreCase));
            }

            if (string.Equals("av1", videoCodec, StringComparison.OrdinalIgnoreCase))
            {
                return Array.FindIndex(_videoProfilesAv1, x => string.Equals(x, profile, StringComparison.OrdinalIgnoreCase));
            }

            return -1;
        }

        /// <summary>
        /// Gets the input video hwaccel argument.
        /// </summary>
        /// <param name="state">Encoding state.</param>
        /// <param name="options">Encoding options.</param>
        /// <returns>Input video hwaccel arguments.</returns>
        internal FfmpegArguments GetInputVideoHwaccelArgs(EncodingJobInfo state, EncodingOptions options)
            => GetInputVideoHwaccelArgs(state, options, SelectVideoEncoder(state, options), out _);

        private FfmpegArguments GetInputVideoHwaccelArgs(EncodingJobInfo state, EncodingOptions options, VideoEncoderSelection encoder, out HardwareDecoderPlan decoder)
        {
            decoder = default;
            if (!state.IsVideoRequest || IsCopyCodec(encoder.Name))
            {
                return FfmpegArguments.Empty;
            }

            var input = GetHardwareVideoDecoder(state, options);
            if (input.IsSoftware && encoder.Device == HardwareAccelerationType.none)
            {
                return FfmpegArguments.Empty;
            }

            var plan = CaptureHardwareDevice(state, options, input);
            if (plan is null)
            {
                return FfmpegArguments.Empty;
            }

            decoder = input;
            return HardwareDeviceRenderer.Render(plan, input);
        }

        private HardwareDevicePlan CaptureHardwareDevice(EncodingJobInfo state, EncodingOptions options, HardwareDecoderPlan decoder)
        {
            var linux = OperatingSystem.IsLinux();
            var windows = OperatingSystem.IsWindows();
            switch (options.HardwareAccelerationType)
            {
                case HardwareAccelerationType.vaapi when linux && _mediaEncoder.SupportsHwaccel("vaapi"):
                    return CaptureVaapiDevice(state, options, decoder);
                case HardwareAccelerationType.qsv when (linux || windows) && _mediaEncoder.SupportsHwaccel("qsv"):
                    var openCl = (_mediaEncoder.SupportsHwaccel("vaapi") || _mediaEncoder.SupportsHwaccel("d3d11va"))
                        && IsHwTonemapAvailable(state, options) && IsOpenclFullSupported();
                    if (linux)
                    {
                        return new HardwareDevicePlan.QsvLinux(
                            File.Exists(options.QsvDevice) ? options.QsvDevice : null,
                            _mediaEncoder.EncoderVersion >= _minFFmpegVaapiDeviceVendorId,
                            openCl);
                    }

                    return new HardwareDevicePlan.QsvWindows(
                        int.TryParse(options.QsvDevice, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ? Math.Max(0, index) : null,
                        openCl);
                case HardwareAccelerationType.nvenc when (linux || windows) && IsCudaFullSupported():
                    return new HardwareDevicePlan.Cuda();
                case HardwareAccelerationType.amf when windows && _mediaEncoder.SupportsHwaccel("d3d11va"):
                    return new HardwareDevicePlan.Amf(IsOpenclFullSupported());
                case HardwareAccelerationType.videotoolbox when OperatingSystem.IsMacOS() && _mediaEncoder.SupportsHwaccel("videotoolbox"):
                    return new HardwareDevicePlan.VideoToolbox();
                case HardwareAccelerationType.rkmpp when linux && _mediaEncoder.SupportsHwaccel("rkmpp"):
                    return new HardwareDevicePlan.Rkmpp(decoder.IsSoftware && IsHwTonemapAvailable(state, options) && IsOpenclFullSupported());
                default:
                    return null;
            }
        }

        private HardwareDevicePlan CaptureVaapiDevice(EncodingJobInfo state, EncodingOptions options, HardwareDecoderPlan decoder)
        {
            var driver = _mediaEncoder.IsVaapiDeviceInteliHD ? HardwareDevicePlan.VaapiDriver.IntelIhd
                : _mediaEncoder.IsVaapiDeviceInteli965 ? HardwareDevicePlan.VaapiDriver.IntelI965
                : _mediaEncoder.IsVaapiDeviceAmd ? HardwareDevicePlan.VaapiDriver.Amd
                : HardwareDevicePlan.VaapiDriver.Other;
            if (driver == HardwareDevicePlan.VaapiDriver.Amd && SupportsAmdVulkanInterop())
            {
                return new HardwareDevicePlan.AmdVulkan(options.VaapiDevice ?? "/dev/dri/renderD128");
            }

            var intel = driver is HardwareDevicePlan.VaapiDriver.IntelIhd or HardwareDevicePlan.VaapiDriver.IntelI965;
            return new HardwareDevicePlan.Vaapi(
                File.Exists(options.VaapiDevice) ? options.VaapiDevice : null,
                driver,
                (!intel || decoder.IsSoftware) && IsHwTonemapAvailable(state, options) && IsOpenclFullSupported());
        }

        private bool SupportsAmdVulkanInterop()
            => IsVulkanFullSupported() && _mediaEncoder.IsVaapiDeviceSupportVulkanDrmInterop
                && Environment.OSVersion.Version >= _minKernelVersionAmdVkFmtModifier;

        /// <summary>
        /// Gets the input argument.
        /// </summary>
        /// <param name="state">Encoding state.</param>
        /// <param name="options">Encoding options.</param>
        /// <param name="allowHardwareEncoding">Whether this job permits hardware encoding independently of decoding.</param>
        /// <returns>Input arguments and the video encoder used to plan device initialization.</returns>
        public (FfmpegArguments Input, string VideoEncoder) BuildInput(EncodingJobInfo state, EncodingOptions options, bool allowHardwareEncoding = true)
        {
            var encoder = state.IsVideoRequest
                ? SelectVideoEncoder(state, options, allowHardwareEncoding)
                : new VideoEncoderSelection("copy", HardwareAccelerationType.none);
            var inputVidHwaccelArgs = GetInputVideoHwaccelArgs(state, options, encoder, out var decoder);
            return (_inputs.Build(state, options, inputVidHwaccelArgs, decoder.IsSoftware), encoder.Name);
        }

        /// <summary>
        /// Determines whether the specified stream is H264.
        /// </summary>
        /// <param name="stream">The stream.</param>
        /// <returns><c>true</c> if the specified stream is H264; otherwise, <c>false</c>.</returns>
        public static bool IsH264(MediaStream stream)
        {
            var codec = stream.Codec ?? string.Empty;

            return codec.Contains("264", StringComparison.OrdinalIgnoreCase)
                    || codec.Contains("avc", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsH265(MediaStream stream)
        {
            var codec = stream.Codec ?? string.Empty;

            return codec.Contains("265", StringComparison.OrdinalIgnoreCase)
                || codec.Contains("hevc", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsAv1(MediaStream stream)
        {
            var codec = stream.Codec ?? string.Empty;

            return codec.Contains("av1", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsDoviWithHdr10Bl(MediaStream stream)
        {
            var rangeType = stream?.VideoRangeType;

            return rangeType is VideoRangeType.DOVIWithHDR10
                or VideoRangeType.DOVIWithEL
                or VideoRangeType.DOVIWithHDR10Plus
                or VideoRangeType.DOVIWithELHDR10Plus
                or VideoRangeType.DOVIInvalid;
        }

        public static bool IsDovi(MediaStream stream)
        {
            var rangeType = stream?.VideoRangeType;

            return IsDoviWithHdr10Bl(stream)
                   || (rangeType is VideoRangeType.DOVI
                       or VideoRangeType.DOVIWithHLG
                       or VideoRangeType.DOVIWithSDR);
        }

        public static bool IsHdr10Plus(MediaStream stream)
        {
            var rangeType = stream?.VideoRangeType;

            return rangeType is VideoRangeType.HDR10Plus
                       or VideoRangeType.DOVIWithHDR10Plus
                       or VideoRangeType.DOVIWithELHDR10Plus;
        }

        public static string GetSegmentFileExtension(string segmentContainer)
        {
            if (!string.IsNullOrWhiteSpace(segmentContainer))
            {
                return "." + segmentContainer;
            }

            return ".ts";
        }

        /// <summary>
        /// Gets the text subtitle param.
        /// </summary>
        /// <param name="state">The state.</param>
        /// <param name="enableAlpha">Enable alpha processing.</param>
        /// <param name="enableSub2video">Enable sub2video mode.</param>
        /// <returns>System.String.</returns>
        public string GetTextSubtitlesFilter(EncodingJobInfo state, bool enableAlpha, bool enableSub2video)
        {
            var seconds = Math.Round(TimeSpan.FromTicks(state.StartTimeTicks ?? 0).TotalSeconds);

            // hls always copies timestamps
            var setPtsParam = state.CopyTimestamps || state.TranscodingType != TranscodingJobType.Progressive
                ? string.Empty
                : string.Format(CultureInfo.InvariantCulture, ",setpts=PTS -{0}/TB", seconds);

            var alphaParam = enableAlpha ? ":alpha=1" : string.Empty;
            var sub2videoParam = enableSub2video ? ":sub2video=1" : string.Empty;

            var fontPath = _pathManager.GetAttachmentFolderPath(state.MediaSource.Id);
            var fontParam = fontPath is null
                ? string.Empty
                : string.Format(
                    CultureInfo.InvariantCulture,
                    ":fontsdir='{0}'",
                    _mediaEncoder.EscapeSubtitleFilterPath(fontPath));

            if (state.SubtitleStream.IsExternal)
            {
                var charsetParam = string.Empty;

                if (!string.IsNullOrEmpty(state.SubtitleStream.Language))
                {
                    var charenc = _subtitleEncoder.GetSubtitleFileCharacterSet(
                            state.SubtitleStream,
                            state.SubtitleStream.Language,
                            state.MediaSource,
                            CancellationToken.None).GetAwaiter().GetResult();

                    if (!string.IsNullOrEmpty(charenc))
                    {
                        charsetParam = ":charenc=" + charenc;
                    }
                }

                return string.Format(
                    CultureInfo.InvariantCulture,
                    "subtitles=f='{0}'{1}{2}{3}{4}{5}",
                    _mediaEncoder.EscapeSubtitleFilterPath(state.SubtitleStream.Path),
                    charsetParam,
                    alphaParam,
                    sub2videoParam,
                    fontParam,
                    setPtsParam);
            }

            var subtitlePath = _subtitleEncoder.GetSubtitleFilePath(
                    state.SubtitleStream,
                    state.MediaSource,
                    CancellationToken.None).GetAwaiter().GetResult();

            return string.Format(
                CultureInfo.InvariantCulture,
                "subtitles=f='{0}'{1}{2}{3}{4}",
                _mediaEncoder.EscapeSubtitleFilterPath(subtitlePath),
                alphaParam,
                sub2videoParam,
                fontParam,
                setPtsParam);
        }

        /// <summary>
        /// Builds video quality arguments shared by HLS and progressive output.
        /// </summary>
        /// <param name="state">Encoding state.</param>
        /// <param name="videoEncoder">Selected FFmpeg encoder.</param>
        /// <param name="encodingOptions">Encoding options.</param>
        /// <returns>Ordered FFmpeg arguments.</returns>
        public string GetVideoQualityParam(EncodingJobInfo state, string videoEncoder, EncodingOptions encodingOptions)
            => VideoQualityRenderer.Render(CaptureVideoQuality(state, videoEncoder, encodingOptions));

        private VideoQualityPlan CaptureVideoQuality(EncodingJobInfo state, string videoEncoder, EncodingOptions options)
        {
            var encoder = videoEncoder.ToUpperInvariant();
            var vaapi = encoder is "H264_VAAPI" or "HEVC_VAAPI" or "AV1_VAAPI";
            var ihd = vaapi && _mediaEncoder.IsVaapiDeviceInteliHD;
            var i965 = vaapi && _mediaEncoder.IsVaapiDeviceInteli965;
            var intelLowPower = options.HardwareAccelerationType switch
            {
                HardwareAccelerationType.vaapi when ihd || i965 => encoder switch
                {
                    "H264_VAAPI" => options.EnableIntelLowPowerH264HwEncoder,
                    "HEVC_VAAPI" => options.EnableIntelLowPowerHevcHwEncoder,
                    _ => false
                },
                HardwareAccelerationType.qsv => encoder switch
                {
                    "H264_QSV" => options.EnableIntelLowPowerH264HwEncoder,
                    "HEVC_QSV" => options.EnableIntelLowPowerHevcHwEncoder,
                    _ => false
                },
                _ => false
            };

            var workaround = options.HardwareAccelerationType == HardwareAccelerationType.qsv
                && encoder is "H264_QSV" or "HEVC_QSV"
                && NeedsI915Workaround(state, options);
            var codec = state.ActualOutputVideoCodec?.ToUpperInvariant() switch
            {
                "H265" or "HEVC" => "hevc",
                _ => state.ActualOutputVideoCodec
            };
            var profile = string.Equals(codec, "hevc", StringComparison.Ordinal)
                ? GetHevcOutputProfile(state, videoEncoder)
                : WhiteSpaceRegex().Replace(state.GetRequestedProfiles(codec).FirstOrDefault() ?? string.Empty, string.Empty).ToLowerInvariant();
            var level = state.GetRequestedLevel(codec);
            var strictBuffer = string.Equals(codec, "h264", StringComparison.OrdinalIgnoreCase)
                && double.TryParse(level, CultureInfo.InvariantCulture, out var requestedLevel)
                && requestedLevel < 51;
            var rateControl = new VideoRateControlPlan(
                encoder,
                options.EncoderPreset,
                encoder == "LIBX265" ? options.H265Crf : options.H264Crf,
                state.OutputVideoBitrate,
                strictBuffer,
                ihd,
                i965);
            return new VideoQualityPlan(
                rateControl,
                intelLowPower,
                workaround,
                VideoRateArguments.GetFramerate(state),
                GetVideoProfileScore(codec, profile) < 0 ? string.Empty : profile,
                VideoQualityPlan.NormalizeLevel(codec, level),
                encoder == "LIBSVTAV1" && _mediaEncoder.EncoderVersion >= _minFFmpegSvtAv1Params,
                encoder is "H264_VAAPI" or "HEVC_VAAPI" && _mediaEncoder.EncoderVersion >= _minFFmpegVaapiH26xEncA53CcSei);
        }

        // Linux i915 hang with OpenCL tone mapping (intel/media-driver#1456).
        private bool NeedsI915Workaround(EncodingJobInfo state, EncodingOptions options)
        {
            if (!OperatingSystem.IsLinux())
            {
                return false;
            }

            var ver = Environment.OSVersion.Version;
            var fixedKernel60 = ver.Major == 6 && ver.Minor == 0 && ver >= _minFixedKernel60i915Hang;
            if (fixedKernel60 || ver < _minKerneli915Hang || ver > _maxKerneli915Hang)
            {
                return false;
            }

            var decoder = GetHardwareVideoDecoder(state, options).Backend;
            return (decoder == DecoderBackend.Qsv || decoder == DecoderBackend.Vaapi)
                && _mediaEncoder.SupportsHwaccel("qsv")
                && IsVaapiSupported(state)
                && IsOpenclFullSupported()
                && !IsIntelVppTonemapAvailable(state, options)
                && IsHwTonemapAvailable(state, options);
        }

        /// <summary>
        /// Enforces the resolution limit.
        /// </summary>
        /// <param name="state">The state.</param>
        public void EnforceResolutionLimit(EncodingJobInfo state)
        {
            var videoRequest = state.BaseRequest;

            // Switch the incoming params to be ceilings rather than fixed values
            videoRequest.MaxWidth = videoRequest.MaxWidth ?? videoRequest.Width;
            videoRequest.MaxHeight = videoRequest.MaxHeight ?? videoRequest.Height;

            videoRequest.Width = null;
            videoRequest.Height = null;
        }

        private static VideoGeometry CaptureGeometry(EncodingJobInfo state, bool swap, int? maxHeight)
        {
            var stream = state.VideoStream;
            var request = state.BaseRequest;
            return VideoGeometry.Resolve(
                swap ? stream?.Height : stream?.Width,
                swap ? stream?.Width : stream?.Height,
                request.Width,
                request.Height,
                request.MaxWidth,
                maxHeight);
        }

        private VideoToneMapping CaptureToneMapping(EncodingOptions options, bool fullRange)
            => new(
                options.TonemappingAlgorithm,
                VideoToneMapping.SupportedMode(options.TonemappingMode, _mediaEncoder.EncoderVersion),
                fullRange ? TonemappingRange.pc : options.TonemappingRange,
                options.TonemappingPeak,
                options.TonemappingDesat,
                options.TonemappingParam);

        private string CaptureDeinterlacing(EncodingJobInfo state, EncodingOptions options, DeinterlaceTarget target)
        {
            if (!IsDeinterlaceAvailable(state))
            {
                return null;
            }

            var doubleRate = VideoDeinterlacing.UseDoubleRate(options.DeinterlaceDoubleRate, state.VideoStream?.ReferenceFrameRate);
            var bwdif = options.DeinterlaceMethod == DeinterlaceMethod.bwdif;
            var plan = new VideoDeinterlacing(doubleRate, bwdif);
            return target switch
            {
                DeinterlaceTarget.Software => SoftwarePipelineRenderer.RenderDeinterlacing(options.DeinterlaceMethod.ToString(), doubleRate),
                DeinterlaceTarget.Cuda => NvidiaPipelineRenderer.RenderDeinterlacing(bwdif && _mediaEncoder.SupportsFilter("bwdif_cuda"), doubleRate),
                DeinterlaceTarget.Vaapi => plan.Vaapi(),
                DeinterlaceTarget.Qsv => VideoDeinterlacing.Qsv(),
                DeinterlaceTarget.OpenCl => _mediaEncoder.SupportsFilter("yadif_opencl") && _mediaEncoder.SupportsFilter("bwdif_opencl")
                    ? plan.OpenCl()
                    : string.Empty,
                DeinterlaceTarget.VideoToolbox => (plan with { UseBwdif = bwdif && _mediaEncoder.SupportsFilter("bwdif_videotoolbox") }).VideoToolbox(),
                _ => throw new ArgumentOutOfRangeException(nameof(target))
            };
        }

        // Capture once at the orchestration edge. The renderer cannot re-read the job, configuration
        // or capabilities, and cannot re-decide a retained Sessions execution request.
        internal SoftwarePipelinePlan CaptureSoftwarePipeline(EncodingJobInfo state, EncodingOptions options, string videoEncoder)
        {
            var softwareDecoder = GetHardwareVideoDecoder(state, options).IsSoftware;
            var pixelFormat = softwareDecoder ? "yuv420p" : "nv12";
            if (string.Equals(videoEncoder, "libx265", StringComparison.OrdinalIgnoreCase)
                && GetHevcOutputProfile(state, videoEncoder) == "main10")
            {
                pixelFormat = "yuv420p10le";
            }

            if (videoEncoder.Contains("vaapi", StringComparison.OrdinalIgnoreCase))
            {
                pixelFormat = "nv12";
            }
            else if (videoEncoder.Contains("h264_v4l2m2m", StringComparison.OrdinalIgnoreCase))
            {
                pixelFormat = "yuv420p";
            }

            var tonemap = IsSwTonemapAvailable(state, options);
            var scaling = new SoftwareScalingPlan(
                videoEncoder,
                state.MediaSource.Video3DFormat,
                state.BaseRequest.Width,
                state.BaseRequest.Height,
                state.BaseRequest.MaxWidth,
                state.BaseRequest.MaxHeight);
            SoftwarePipelinePlan.Subtitle subtitles = null;
            if (state.SubtitleStream is not null && ShouldEncodeSubtitle(state))
            {
                if (state.SubtitleStream.IsTextSubtitleStream)
                {
                    subtitles = new SoftwarePipelinePlan.Subtitle.Text(GetTextSubtitlesFilter(state, false, false));
                }
                else
                {
                    var swap = state.VideoStream?.Rotation is 90 or -90;
                    var geometry = CaptureGeometry(state, swap, scaling.MaxHeight);
                    subtitles = new SoftwarePipelinePlan.Subtitle.Graphical(geometry.GraphicalSubtitle(state.SubtitleStream.Width, state.SubtitleStream.Height));
                }
            }

            return new SoftwarePipelinePlan(
                pixelFormat,
                VideoFilterGraph.ColorProperties(state.VideoStream?.ColorTransfer, tonemap),
                CaptureDeinterlacing(state, options, DeinterlaceTarget.Software),
                scaling,
                tonemap ? new SoftwarePipelinePlan.ToneMapping(
                    options.TonemappingAlgorithm.ToString(),
                    options.TonemappingDesat,
                    options.TonemappingPeak,
                    options.TonemappingParam,
                    options.TonemappingRange is TonemappingRange.tv or TonemappingRange.pc ? options.TonemappingRange.ToString() : null,
                    state.VideoStream.VideoRangeType == VideoRangeType.DOVI ? "yuv420p" : pixelFormat) : null,
                subtitles);
        }

        /// <summary>
        /// Gets the parameter of Nvidia NVENC filter chain.
        /// </summary>
        /// <param name="state">Encoding state.</param>
        /// <param name="options">Encoding options.</param>
        /// <param name="videoEncoder">Video encoder to use.</param>
        /// <returns>The tuple contains three lists: main, sub and overlay filters.</returns>
        private (ImmutableArray<string> MainFilters, ImmutableArray<string> SubFilters, ImmutableArray<string> OverlayFilters) RenderNvidiaFilterChain(
            EncodingJobInfo state,
            EncodingOptions options,
            string videoEncoder)
        {
            var videoDecoder = GetHardwareVideoDecoder(state, options);
            var softwareDecoder = videoDecoder.IsSoftware;
            var softwareEncoder = !videoEncoder.Contains("nvenc", StringComparison.OrdinalIgnoreCase);
            if ((softwareDecoder && softwareEncoder)
                || !IsCudaFullSupported()
                || !_mediaEncoder.SupportsFilter("alphasrc"))
            {
                return SoftwarePipelineRenderer.Render(CaptureSoftwarePipeline(state, options, videoEncoder));
            }

            return NvidiaPipelineRenderer.Render(CaptureNvidiaPipeline(state, options, videoDecoder.Backend == DecoderBackend.Cuda, videoEncoder));
        }

        // Resolve mutable state, hardware support and subtitle paths only at this boundary.
        // The renderer owns filter ordering and surface transfers; it cannot re-probe or re-plan.
        internal NvidiaPipelinePlan CaptureNvidiaPipeline(EncodingJobInfo state, EncodingOptions options, bool cudaInput, string videoEncoder)
        {
            var nvencOutput = videoEncoder.Contains("nvenc", StringComparison.OrdinalIgnoreCase);
            var tonemap = IsHwTonemapAvailable(state, options);
            var rotation = VideoGeometry.Transpose(state.VideoStream?.Rotation);
            var transpose = rotation.Length > 0 && _mediaEncoder.SupportsFilter("transpose_cuda");
            var swap = state.VideoStream?.Rotation is 90 or -90 && (!cudaInput || transpose);
            var request = state.BaseRequest;
            var geometry = CaptureGeometry(state, swap, request.MaxHeight);
            var cudaFormat = tonemap ? (IsVideoStreamHevcRext(state) ? "p010" : string.Empty) : "yuv420p";
            NvidiaPipelinePlan.Subtitle subtitles = null;
            if (state.SubtitleStream is { } subtitle && ShouldEncodeSubtitle(state))
            {
                if (subtitle.IsTextSubtitleStream)
                {
                    var cudaOverlay = cudaInput && nvencOutput;
                    var ass = string.Equals(subtitle.Codec, "ass", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(subtitle.Codec, "ssa", StringComparison.OrdinalIgnoreCase);
                    var frameRate = ass ? Math.Min(state.VideoStream?.RealFrameRate ?? 25, 60) : 10;
                    subtitles = cudaOverlay
                        ? new NvidiaPipelinePlan.Subtitle.CudaText(
                            GetTextSubtitlesFilter(state, true, true),
                            geometry.AlphaSource(request.StartTimeTicks, frameRate),
                            _mediaEncoder.SupportsFilterWithOption(FilterOptionType.OverlayCudaAlphaFormat))
                        : new NvidiaPipelinePlan.Subtitle.Text(GetTextSubtitlesFilter(state, false, false));
                }
                else
                {
                    subtitles = new NvidiaPipelinePlan.Subtitle.Graphical(geometry.GraphicalSubtitle(subtitle.Width, subtitle.Height));
                }
            }

            var deinterlace = CaptureDeinterlacing(state, options, cudaInput ? DeinterlaceTarget.Cuda : DeinterlaceTarget.Software);
            return new NvidiaPipelinePlan(
                cudaInput,
                nvencOutput,
                VideoFilterGraph.ColorProperties(state.VideoStream?.ColorTransfer, tonemap),
                deinterlace,
                cudaInput && transpose ? rotation : null,
                new SoftwareScalingPlan(videoEncoder, state.MediaSource.Video3DFormat, request.Width, request.Height, request.MaxWidth, request.MaxHeight),
                cudaInput ? geometry.Scale("scale_cuda", cudaFormat) : string.Empty,
                tonemap ? CaptureToneMapping(options, videoEncoder.Contains("mjpeg", StringComparison.OrdinalIgnoreCase)).Render("tonemap_cuda", "yuv420p") : null,
                subtitles);
        }

        internal AmfPipelinePlan CaptureAmfPipeline(EncodingJobInfo state, EncodingOptions options, string videoEncoder)
        {
            var decoder = GetHardwareVideoDecoder(state, options);
            if (!OperatingSystem.IsWindows() || !_mediaEncoder.SupportsHwaccel("d3d11va") || !IsOpenclFullSupported()
                || !_mediaEncoder.SupportsFilter("alphasrc") || (decoder.IsSoftware && !videoEncoder.Contains("amf", StringComparison.OrdinalIgnoreCase)))
            {
                return new AmfPipelinePlan.Software(CaptureSoftwarePipeline(state, options, videoEncoder));
            }

            return CaptureAmfHardwarePipeline(state, options, decoder.Backend, videoEncoder);
        }

        internal AmfPipelinePlan CaptureAmfHardwarePipeline(EncodingJobInfo state, EncodingOptions options, DecoderBackend decoder, string videoEncoder)
        {
            var hardwareInput = decoder == DecoderBackend.D3d11;
            var hardwareOutput = videoEncoder.Contains("amf", StringComparison.OrdinalIgnoreCase);
            var tonemap = IsHwTonemapAvailable(state, options);
            var rotation = VideoGeometry.Transpose(state.VideoStream?.Rotation);
            var transpose = rotation.Length > 0 && _mediaEncoder.SupportsFilterWithOption(FilterOptionType.TransposeOpenclReversal);
            var swap = state.VideoStream?.Rotation is 90 or -90 && (!hardwareInput || transpose);
            var request = state.BaseRequest;
            var geometry = CaptureGeometry(state, swap, request.MaxHeight);
            var hardwareOverlay = (hardwareInput && hardwareOutput) || (!hardwareInput && tonemap);
            AmfPipelinePlan.Subtitle subtitles = null;
            if (state.SubtitleStream is { } subtitle && ShouldEncodeSubtitle(state))
            {
                if (subtitle.IsTextSubtitleStream)
                {
                    var ass = string.Equals(subtitle.Codec, "ass", StringComparison.OrdinalIgnoreCase) || string.Equals(subtitle.Codec, "ssa", StringComparison.OrdinalIgnoreCase);
                    var fps = ass ? Math.Min(state.VideoStream?.RealFrameRate ?? 25, 60) : 10;
                    subtitles = hardwareOverlay
                        ? new AmfPipelinePlan.Subtitle.OverlayText(
                            geometry.AlphaSource(request.StartTimeTicks, fps),
                            GetTextSubtitlesFilter(state, true, true),
                            _mediaEncoder.SupportsFilterWithOption(FilterOptionType.OverlayOpenclAlphaFormat))
                        : new AmfPipelinePlan.Subtitle.Text(GetTextSubtitlesFilter(state, false, false));
                }
                else
                {
                    subtitles = new AmfPipelinePlan.Subtitle.Graphical(geometry.GraphicalSubtitle(subtitle.Width, subtitle.Height));
                }
            }

            return new AmfPipelinePlan.Hardware(
                hardwareInput,
                hardwareOutput,
                VideoFilterGraph.ColorProperties(state.VideoStream?.ColorTransfer, tonemap),
                CaptureDeinterlacing(state, options, hardwareInput ? DeinterlaceTarget.OpenCl : DeinterlaceTarget.Software),
                new SoftwareScalingPlan(videoEncoder, state.MediaSource.Video3DFormat, request.Width, request.Height, request.MaxWidth, request.MaxHeight),
                transpose ? rotation : null,
                hardwareInput ? geometry.Scale("scale_opencl", tonemap ? string.Empty : "nv12") : string.Empty,
                tonemap ? CaptureToneMapping(options, videoEncoder.Contains("mjpeg", StringComparison.OrdinalIgnoreCase)).Render("tonemap_opencl", "nv12") : null,
                subtitles);
        }

        // Resolve the native route once. This is a capability decision, not a client/server
        // compatibility branch; all graph composition is delegated to the pure renderer.
        internal QsvPipelinePlan CaptureQsvPipeline(EncodingJobInfo state, EncodingOptions options, string videoEncoder)
        {
            var decoder = GetHardwareVideoDecoder(state, options);
            var supported = _mediaEncoder.SupportsHwaccel("qsv") && IsOpenclFullSupported();
            var vaapi = OperatingSystem.IsLinux() && IsVaapiSupported(state) && supported;
            var d3d11 = OperatingSystem.IsWindows() && _mediaEncoder.SupportsHwaccel("d3d11va") && supported;
            if ((decoder.IsSoftware && !videoEncoder.Contains("qsv", StringComparison.OrdinalIgnoreCase))
                || (!vaapi && !d3d11) || !_mediaEncoder.SupportsFilter("alphasrc"))
            {
                return new QsvPipelinePlan.Software(CaptureSoftwarePipeline(state, options, videoEncoder));
            }

            return CaptureQsvHardwarePipeline(state, options, decoder.Backend, videoEncoder, vaapi);
        }

        // The native route supplies its selected backend and decoder. Keeping capture separate
        // also allows both backend renderers to be characterized without impersonating an OS.
        internal QsvPipelinePlan CaptureQsvHardwarePipeline(EncodingJobInfo state, EncodingOptions options, DecoderBackend decoder, string videoEncoder, bool vaapi)
        {
            var surface = decoder == DecoderBackend.Qsv ? QsvPipelinePlan.Surface.Qsv
                : decoder == DecoderBackend.Vaapi ? QsvPipelinePlan.Surface.Vaapi
                : decoder == DecoderBackend.D3d11 ? QsvPipelinePlan.Surface.D3d11 : QsvPipelinePlan.Surface.Memory;
            var hardwareInput = surface != QsvPipelinePlan.Surface.Memory;
            var qsvOutput = videoEncoder.Contains("qsv", StringComparison.OrdinalIgnoreCase);
            var mjpeg = videoEncoder.Contains("mjpeg", StringComparison.OrdinalIgnoreCase);
            var vpp = IsIntelVppTonemapAvailable(state, options);
            var opencl = !vpp && IsHwTonemapAvailable(state, options);
            var rotation = VideoGeometry.Transpose(state.VideoStream?.Rotation);
            var transpose = rotation.Length > 0;
            var swap = state.VideoStream?.Rotation is 90 or -90;
            var request = state.BaseRequest;
            var geometry = CaptureGeometry(state, swap, request.MaxHeight);
            var hardwareOverlay = hardwareInput && qsvOutput;
            var overlay = hardwareOverlay ? CaptureGeometry(state, swap, 1080) : geometry;
            QsvPipelinePlan.Subtitle subtitles = null;
            if (state.SubtitleStream is { } subtitle && ShouldEncodeSubtitle(state))
            {
                if (subtitle.IsTextSubtitleStream)
                {
                    var ass = string.Equals(subtitle.Codec, "ass", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(subtitle.Codec, "ssa", StringComparison.OrdinalIgnoreCase);
                    var frameRate = ass ? Math.Min(state.VideoStream?.RealFrameRate ?? 25, 60) : 10;
                    subtitles = hardwareOverlay
                        ? new QsvPipelinePlan.Subtitle.OverlayText(
                            overlay.AlphaSource(request.StartTimeTicks, frameRate),
                            GetTextSubtitlesFilter(state, true, true))
                        : new QsvPipelinePlan.Subtitle.Text(GetTextSubtitlesFilter(state, false, false));
                }
                else
                {
                    subtitles = new QsvPipelinePlan.Subtitle.Graphical(overlay.GraphicalSubtitle(subtitle.Width, subtitle.Height));
                }
            }

            var rext = IsVideoStreamHevcRext(state);
            var adjustments = VideoProcAmp.Resolve(options.VppTonemappingBrightness, options.VppTonemappingContrast);
            var secondPass = !vaapi && vpp && (rext || adjustments.Brightness.HasValue || adjustments.Contrast.HasValue);
            var format = vaapi
                ? (vpp || opencl ? (((surface == QsvPipelinePlan.Surface.Qsv && transpose) || rext) ? "p010" : string.Empty) : "nv12")
                : (secondPass ? "p010" : opencl ? (transpose || rext ? "p010" : string.Empty) : "nv12");
            var nativeVaapi = vaapi && surface == QsvPipelinePlan.Surface.Vaapi;
            var deinterlaceTarget = !hardwareInput ? DeinterlaceTarget.Software : nativeVaapi ? DeinterlaceTarget.Vaapi : DeinterlaceTarget.Qsv;
            var scaling = hardwareInput ? geometry.Scale(nativeVaapi ? "scale_vaapi" : "vpp_qsv", format, !nativeVaapi && transpose && swap) : string.Empty;
            var input = new QsvPipelinePlan.Inputs(
                surface,
                qsvOutput,
                mjpeg,
                VideoFilterGraph.ColorProperties(state.VideoStream?.ColorTransfer, vpp || opencl),
                CaptureDeinterlacing(state, options, deinterlaceTarget),
                transpose ? rotation : null,
                new SoftwareScalingPlan(videoEncoder, state.MediaSource.Video3DFormat, request.Width, request.Height, request.MaxWidth, request.MaxHeight),
                scaling,
                _mediaEncoder.EncoderVersion >= _minFFmpegQsvVppOutRangeOption,
                _mediaEncoder.EncoderVersion >= _minFFmpegQsvVppScaleModeOption,
                subtitles,
                geometry.Width,
                geometry.Height);
            QsvPipelinePlan.ToneMapping tone = null;
            if (opencl)
            {
                tone = new QsvPipelinePlan.ToneMapping.OpenCl(CaptureToneMapping(options, mjpeg).Render("tonemap_opencl", "nv12"));
            }
            else if (vpp)
            {
                tone = vaapi
                    ? new QsvPipelinePlan.ToneMapping.VaapiVpp(adjustments.VaapiToneMap())
                    : new QsvPipelinePlan.ToneMapping.WindowsVpp(secondPass, adjustments.Brightness, adjustments.Contrast, VideoFilterGraph.ColorProperties(state.VideoStream?.ColorTransfer, false));
            }

            return vaapi ? new QsvPipelinePlan.Vaapi(input, tone) : new QsvPipelinePlan.D3d11(input, tone);
        }

        // Capture one strategy at the orchestration boundary. Renderers never query capabilities,
        // resolve paths or read the mutable retained-plan encoding request themselves.
        internal VaapiPipelinePlan CaptureVaapiPipeline(EncodingJobInfo state, EncodingOptions options, string videoEncoder)
        {
            var decoder = GetHardwareVideoDecoder(state, options);
            var vaapiInput = decoder.Backend == DecoderBackend.Vaapi;
            var vaapiOutput = videoEncoder.Contains("vaapi", StringComparison.OrdinalIgnoreCase);
            var fullSupport = OperatingSystem.IsLinux() && IsVaapiSupported(state) && IsVaapiFullSupported();
            if ((!vaapiInput && !vaapiOutput) || !fullSupport || !IsOpenclFullSupported() || !_mediaEncoder.SupportsFilter("alphasrc"))
            {
                return new VaapiPipelinePlan.Software(CaptureSoftwarePipeline(state, options, videoEncoder), vaapiOutput);
            }

            var intel = _mediaEncoder.IsVaapiDeviceInteliHD;
            var amd = !intel && _mediaEncoder.IsVaapiDeviceAmd && SupportsAmdVulkanInterop();
            var mjpeg = videoEncoder.Contains("mjpeg", StringComparison.OrdinalIgnoreCase);
            var vpp = intel && vaapiInput && IsIntelVppTonemapAvailable(state, options);
            var opencl = !amd && !vpp && IsHwTonemapAvailable(state, options);
            var vulkan = amd && IsVulkanHwTonemapAvailable(state, options);
            var tonemap = vpp || opencl || vulkan;
            var rotation = VideoGeometry.Transpose(state.VideoStream?.Rotation);
            var transpose = rotation.Length > 0 && (intel || (amd && vaapiInput));
            var swap = state.VideoStream?.Rotation is 90 or -90 && (!vaapiInput || transpose);
            var request = state.BaseRequest;
            var geometry = CaptureGeometry(state, swap, request.MaxHeight);
            var hardwareOverlay = amd || (intel && vaapiInput && vaapiOutput);
            var overlay = intel && hardwareOverlay ? CaptureGeometry(state, swap, 1080) : geometry;
            VaapiPipelinePlan.Subtitle subtitles = null;
            if (state.SubtitleStream is { } subtitle && ShouldEncodeSubtitle(state))
            {
                if (subtitle.IsTextSubtitleStream)
                {
                    var ass = string.Equals(subtitle.Codec, "ass", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(subtitle.Codec, "ssa", StringComparison.OrdinalIgnoreCase);
                    var frameRate = ass ? Math.Min(state.VideoStream?.RealFrameRate ?? 25, 60) : 10;
                    subtitles = hardwareOverlay
                        ? new VaapiPipelinePlan.Subtitle.OverlayText(
                            overlay.AlphaSource(request.StartTimeTicks, frameRate),
                            GetTextSubtitlesFilter(state, true, true))
                        : new VaapiPipelinePlan.Subtitle.Text(GetTextSubtitlesFilter(state, false, false));
                }
                else
                {
                    subtitles = new VaapiPipelinePlan.Subtitle.Graphical(overlay.GraphicalSubtitle(subtitle.Width, subtitle.Height));
                }
            }

            var hardwareFormat = tonemap && !amd ? (intel && IsVideoStreamHevcRext(state) ? "p010" : string.Empty) : "nv12";
            var scaleGeometry = intel || !swap ? geometry : CaptureGeometry(state, false, request.MaxHeight);
            var input = new VaapiPipelinePlan.Inputs(
                vaapiInput,
                vaapiOutput,
                mjpeg,
                VideoFilterGraph.ColorProperties(state.VideoStream?.ColorTransfer, tonemap),
                CaptureDeinterlacing(state, options, vaapiInput ? DeinterlaceTarget.Vaapi : DeinterlaceTarget.Software),
                transpose ? rotation : null,
                new SoftwareScalingPlan(videoEncoder, state.MediaSource.Video3DFormat, request.Width, request.Height, request.MaxWidth, request.MaxHeight),
                vaapiInput ? scaleGeometry.Scale("scale_vaapi", hardwareFormat) : string.Empty,
                subtitles);
            if (intel)
            {
                var tone = vpp || opencl ? new VaapiPipelinePlan.IntelToneMapping(vpp, vpp
                    ? VideoProcAmp.Resolve(options.VppTonemappingBrightness, options.VppTonemappingContrast).VaapiToneMap()
                    : CaptureToneMapping(options, mjpeg).Render("tonemap_opencl", "nv12")) : null;
                return new VaapiPipelinePlan.Intel(input, tone, geometry.Width, geometry.Height);
            }

            if (amd)
            {
                var import = _mediaEncoder.EncoderVersion < _minFFmpegAlteredVaVkInterop
                    ? VaapiPipelinePlan.VulkanImport.DirectVulkan
                    : !_mediaEncoder.IsVaapiDeviceSupportVulkanDrmModifier
                        ? VaapiPipelinePlan.VulkanImport.DrmVulkanCopy
                        : transpose ? VaapiPipelinePlan.VulkanImport.DrmVulkan : VaapiPipelinePlan.VulkanImport.DrmPrime;
                var libplacebo = vulkan || subtitles is not null
                    ? CaptureToneMapping(options, mjpeg).Libplacebo(geometry, vulkan)
                    : null;
                return new VaapiPipelinePlan.AmdVulkan(input, vulkan, libplacebo, import);
            }

            return new VaapiPipelinePlan.Limited(input, _mediaEncoder.IsVaapiDeviceInteli965, opencl ? CaptureToneMapping(options, mjpeg).Render("tonemap_opencl", "nv12") : null);
        }

        internal VideoToolboxPipelinePlan CaptureVideoToolboxPipeline(EncodingJobInfo state, EncodingOptions options, string videoEncoder)
        {
            var decoder = GetHardwareVideoDecoder(state, options);
            var hardwareOutput = videoEncoder.Contains("videotoolbox", StringComparison.OrdinalIgnoreCase);
            if (!OperatingSystem.IsMacOS() || !IsVideoToolboxFullSupported() || !_mediaEncoder.SupportsFilter("alphasrc")
                || !(hardwareOutput || decoder.Backend == DecoderBackend.VideoToolbox))
            {
                return new VideoToolboxPipelinePlan.Software(CaptureSoftwarePipeline(state, options, videoEncoder));
            }

            return CaptureVideoToolboxHardwarePipeline(state, options, decoder.Backend, videoEncoder);
        }

        internal VideoToolboxPipelinePlan CaptureVideoToolboxHardwarePipeline(EncodingJobInfo state, EncodingOptions options, DecoderBackend decoder, string videoEncoder)
        {
            var nativeTone = IsVideoToolboxTonemapAvailable(state, options);
            var metalTone = !nativeTone && IsHwTonemapAvailable(state, options);
            var rotation = VideoGeometry.Transpose(state.VideoStream?.Rotation);
            var transpose = rotation.Length > 0 && _mediaEncoder.SupportsFilter("transpose_vt");
            var swap = state.VideoStream?.Rotation is 90 or -90 && transpose;
            var request = state.BaseRequest;
            var geometry = CaptureGeometry(state, swap, request.MaxHeight);
            var format = string.Empty;
            if (!string.Equals(state.VideoStream.PixelFormat, "yuv420p", StringComparison.OrdinalIgnoreCase))
            {
                format = metalTone ? (string.Equals(state.VideoStream.PixelFormat, "yuv420p10le", StringComparison.OrdinalIgnoreCase) ? string.Empty : "p010le") : "nv12";
            }

            VideoToolboxPipelinePlan.Subtitle subtitles = null;
            if (state.SubtitleStream is { } subtitle && ShouldEncodeSubtitle(state))
            {
                if (subtitle.IsTextSubtitleStream)
                {
                    var ass = string.Equals(subtitle.Codec, "ass", StringComparison.OrdinalIgnoreCase) || string.Equals(subtitle.Codec, "ssa", StringComparison.OrdinalIgnoreCase);
                    var fps = ass ? Math.Min(state.VideoStream?.RealFrameRate ?? 25, 60) : 10;
                    subtitles = new VideoToolboxPipelinePlan.Subtitle.Text(
                        geometry.AlphaSource(request.StartTimeTicks, fps),
                        GetTextSubtitlesFilter(state, true, true));
                }
                else
                {
                    subtitles = new VideoToolboxPipelinePlan.Subtitle.Graphical(geometry.GraphicalSubtitle(subtitle.Width, subtitle.Height));
                }
            }

            VideoToolboxPipelinePlan.ToneMapping tone = nativeTone ? new VideoToolboxPipelinePlan.ToneMapping.Native()
                : metalTone ? new VideoToolboxPipelinePlan.ToneMapping.Metal(CaptureToneMapping(options, videoEncoder.Contains("mjpeg", StringComparison.OrdinalIgnoreCase)).Render("tonemap_videotoolbox", "nv12")) : null;
            return new VideoToolboxPipelinePlan.Hardware(
                videoEncoder.Contains("videotoolbox", StringComparison.OrdinalIgnoreCase),
                decoder == DecoderBackend.VideoToolbox && _mediaEncoder.EncoderVersion >= _minFFmpegWorkingVtHwSurface,
                CaptureDeinterlacing(state, options, DeinterlaceTarget.VideoToolbox),
                transpose ? rotation : null,
                geometry.Scale("scale_vt", format),
                tone,
                subtitles);
        }

        internal RkmppPipelinePlan CaptureRkmppPipeline(EncodingJobInfo state, EncodingOptions options, string videoEncoder)
        {
            var decoder = GetHardwareVideoDecoder(state, options);
            if (!OperatingSystem.IsLinux() || !IsRkmppFullSupported() || !IsOpenclFullSupported() || !_mediaEncoder.SupportsFilter("alphasrc")
                || (decoder.IsSoftware && !videoEncoder.Contains("rkmpp", StringComparison.OrdinalIgnoreCase)))
            {
                return new RkmppPipelinePlan.Software(CaptureSoftwarePipeline(state, options, videoEncoder));
            }

            return CaptureRkmppHardwarePipeline(state, options, decoder.Backend, videoEncoder);
        }

        internal RkmppPipelinePlan CaptureRkmppHardwarePipeline(EncodingJobInfo state, EncodingOptions options, DecoderBackend decoder, string videoEncoder)
        {
            var hardwareInput = decoder == DecoderBackend.Rkmpp;
            var hardwareOutput = videoEncoder.Contains("rkmpp", StringComparison.OrdinalIgnoreCase);
            var tonemap = IsHwTonemapAvailable(state, options);
            var rotation = VideoGeometry.Transpose(state.VideoStream?.Rotation);
            var transpose = rotation.Length > 0;
            var swap = state.VideoStream?.Rotation is 90 or -90;
            var request = state.BaseRequest;
            var geometry = CaptureGeometry(state, swap, request.MaxHeight);
            var hardwareOverlay = hardwareInput && hardwareOutput;
            var overlay = hardwareOverlay ? CaptureGeometry(state, swap, 1080) : geometry;
            RkmppPipelinePlan.Subtitle subtitles = null;
            if (state.SubtitleStream is { } subtitle && ShouldEncodeSubtitle(state))
            {
                if (subtitle.IsTextSubtitleStream)
                {
                    var ass = string.Equals(subtitle.Codec, "ass", StringComparison.OrdinalIgnoreCase) || string.Equals(subtitle.Codec, "ssa", StringComparison.OrdinalIgnoreCase);
                    var fps = ass ? Math.Min(state.VideoStream?.RealFrameRate ?? 25, 60) : 10;
                    subtitles = hardwareOverlay
                        ? new RkmppPipelinePlan.Subtitle.OverlayText(
                            overlay.AlphaSource(request.StartTimeTicks, fps),
                            GetTextSubtitlesFilter(state, true, true))
                        : new RkmppPipelinePlan.Subtitle.Text(GetTextSubtitlesFilter(state, false, false));
                }
                else
                {
                    subtitles = new RkmppPipelinePlan.Subtitle.Graphical(overlay.GraphicalSubtitle(subtitle.Width, subtitle.Height));
                }
            }

            var swapOutput = transpose && swap;
            var scaling = hardwareInput ? geometry.Scale("vpp_rkrga", tonemap ? "p010" : "nv12", swapOutput) : string.Empty;
            var scalingNeeded = hardwareInput && geometry.Resizes;
            var singlePass = !hardwareInput || (swap ? SupportsRkmppScale(state, 8) : geometry.SupportsRatio(8));
            return new RkmppPipelinePlan.Hardware(
                hardwareInput,
                hardwareOutput,
                videoEncoder.Contains("mjpeg", StringComparison.OrdinalIgnoreCase),
                hardwareOutput && (videoEncoder.Contains("h264", StringComparison.OrdinalIgnoreCase) || videoEncoder.Contains("hevc", StringComparison.OrdinalIgnoreCase)),
                VideoFilterGraph.ColorProperties(state.VideoStream?.ColorTransfer, tonemap),
                hardwareInput ? null : CaptureDeinterlacing(state, options, DeinterlaceTarget.Software),
                new SoftwareScalingPlan(videoEncoder, state.MediaSource.Video3DFormat, request.Width, request.Height, request.MaxWidth, request.MaxHeight),
                transpose ? rotation : null,
                scaling,
                scalingNeeded,
                singlePass,
                tonemap ? CaptureToneMapping(options, videoEncoder.Contains("mjpeg", StringComparison.OrdinalIgnoreCase)).Render("tonemap_opencl", "nv12") : null,
                subtitles,
                geometry.Width,
                geometry.Height);
        }

        /// <summary>
        /// Gets the parameter of video processing filters.
        /// </summary>
        /// <param name="state">Encoding state.</param>
        /// <param name="options">Encoding options.</param>
        /// <param name="outputVideoCodec">Video codec to use.</param>
        /// <returns>The video processing filters parameter.</returns>
        public string GetVideoProcessingFilterParam(
            EncodingJobInfo state,
            EncodingOptions options,
            string outputVideoCodec)
        {
            var videoStream = state.VideoStream;
            if (videoStream is null)
            {
                return string.Empty;
            }

            var chains = options.HardwareAccelerationType switch
            {
                HardwareAccelerationType.vaapi => VaapiPipelineRenderer.Render(CaptureVaapiPipeline(state, options, outputVideoCodec)),
                HardwareAccelerationType.amf => AmfPipelineRenderer.Render(CaptureAmfPipeline(state, options, outputVideoCodec)),
                HardwareAccelerationType.qsv => QsvPipelineRenderer.Render(CaptureQsvPipeline(state, options, outputVideoCodec)),
                HardwareAccelerationType.nvenc => RenderNvidiaFilterChain(state, options, outputVideoCodec),
                HardwareAccelerationType.videotoolbox => VideoToolboxPipelineRenderer.Render(CaptureVideoToolboxPipeline(state, options, outputVideoCodec)),
                HardwareAccelerationType.rkmpp => RkmppPipelineRenderer.Render(CaptureRkmppPipeline(state, options, outputVideoCodec)),
                _ => SoftwarePipelineRenderer.Render(CaptureSoftwarePipeline(state, options, outputVideoCodec)),
            };

            int? videoIndex = null;
            int? subtitleIndex = null;
            var subtitle = state.SubtitleStream;
            if (!chains.OverlayFilters.IsEmpty && subtitle is not null && ShouldEncodeSubtitle(state))
            {
                videoIndex = StreamMapping.FindInputIndex(state.MediaSource.MediaStreams, videoStream);
                if (!subtitle.IsTextSubtitleStream)
                {
                    subtitleIndex = StreamMapping.FindInputIndex(state.MediaSource.MediaStreams, subtitle);
                }
            }

            var frameRate = VideoRateArguments.GetFramerate(state);
            return VideoFilterGraph.Render(
                chains,
                frameRate,
                frameRate.HasValue && IsDeinterlaceAvailable(state),
                videoIndex,
                subtitleIndex,
                subtitle?.IsExternal == true);
        }

        public static int GetVideoColorBitDepth(EncodingJobInfo state)
        {
            if (state.VideoStream is not { } stream)
            {
                return 0;
            }

            // The pixel layout determines which frames the accelerator must handle,
            // even when a container reports a lower bit depth.
            return stream.PixelFormat?.ToUpperInvariant() switch
            {
                "YUV420P10LE" or "YUV422P10LE" or "YUV444P10LE" => 10,
                "YUV420P12LE" or "YUV422P12LE" or "YUV444P12LE" => 12,
                _ => stream.BitDepth ?? 8
            };
        }

        internal HardwareDecoderPlan GetHardwareVideoDecoder(EncodingJobInfo state, EncodingOptions options)
        {
            var stream = state.VideoStream;
            var device = options.HardwareAccelerationType;
            if (stream is null || state.MediaSource is null || IsCopyCodec(state.OutputVideoCodec)
                || state.VideoType is not (VideoType.VideoFile or VideoType.Iso or VideoType.Dvd or VideoType.BluRay)
                || device == HardwareAccelerationType.none)
            {
                return default;
            }

            var codec = HardwareDecoderSelector.CanonicalCodec(stream.Codec);
            if (codec is null || !options.HardwareDecodingCodecs.Contains(codec, StringComparison.OrdinalIgnoreCase))
            {
                return default;
            }

            var depth = GetVideoColorBitDepth(state);
            if (!HardwareDecoderSelector.SupportsFormat(
                device,
                codec,
                stream.PixelFormat,
                depth,
                stream.Profile,
                RuntimeInformation.OSArchitecture == Architecture.Arm64,
                Environment.OSVersion.Version >= new Version(14, 6))
                || !AllowsDecoderDepth(state, options, codec, depth))
            {
                return default;
            }

            var backend = ResolveDecoderBackend(state, options, codec);
            if (backend == DecoderBackend.Software)
            {
                return default;
            }

            var version = _mediaEncoder.EncoderVersion;
            var surface = device switch
            {
                HardwareAccelerationType.qsv => (OperatingSystem.IsLinux() ? IsVaapiSupported(state) : _mediaEncoder.SupportsHwaccel("d3d11va"))
                    && IsOpenclFullSupported() && _mediaEncoder.SupportsFilter("alphasrc"),
                HardwareAccelerationType.vaapi => IsVaapiFullSupported() && IsOpenclFullSupported() && _mediaEncoder.SupportsFilter("alphasrc"),
                HardwareAccelerationType.nvenc => _mediaEncoder.SupportsFilter("alphasrc"),
                HardwareAccelerationType.videotoolbox => version >= _minFFmpegWorkingVtHwSurface && IsVideoToolboxFullSupported(),
                _ => IsOpenclFullSupported() && _mediaEncoder.SupportsFilter("alphasrc")
            };

            var named = HardwareDecoderSelector.NamedDecoder(backend, codec, options.EnableEnhancedNvdecDecoder);
            return HardwareDecoderSelector.Select(
                backend,
                codec,
                depth,
                surface,
                rotated: (stream.Rotation ?? 0) != 0,
                baseline: string.Equals(stream.Profile, "baseline", StringComparison.OrdinalIgnoreCase),
                enhancedNvdec: options.EnableEnhancedNvdecDecoder,
                modernFfmpeg: version >= _minFFmpegImplicitHwaccel,
                allowAfbc: backend == DecoderBackend.Rkmpp && surface && SupportsRkmppScale(state, 8),
                namedDecoder: named is not null && _mediaEncoder.SupportsDecoder(named) ? named : null);
        }

        private bool AllowsDecoderDepth(EncodingJobInfo state, EncodingOptions options, string codec, int depth)
        {
            if (options.HardwareAccelerationType == HardwareAccelerationType.videotoolbox)
            {
                return true;
            }

            if (codec == "hevc" && IsVideoStreamHevcRext(state))
            {
                return (depth > 10 || options.EnableDecodingColorDepth10HevcRext)
                    && (depth != 12 || options.EnableDecodingColorDepth12HevcRext)
                    && (options.HardwareAccelerationType != HardwareAccelerationType.vaapi || _mediaEncoder.IsVaapiDeviceInteliHD);
            }

            return depth != 10 || codec switch
            {
                "hevc" => options.EnableDecodingColorDepth10Hevc,
                "vp9" => options.EnableDecodingColorDepth10Vp9,
                _ => true
            };
        }

        private DecoderBackend ResolveDecoderBackend(EncodingJobInfo state, EncodingOptions options, string codec)
        {
            var windows = OperatingSystem.IsWindows();
            var linux = OperatingSystem.IsLinux();
            return options.HardwareAccelerationType switch
            {
                HardwareAccelerationType.qsv when (!windows && !linux) || !_mediaEncoder.SupportsHwaccel("qsv") => DecoderBackend.Software,
                HardwareAccelerationType.qsv when !options.PreferSystemNativeHwDecoder => DecoderBackend.Qsv,
                HardwareAccelerationType.qsv or HardwareAccelerationType.amf when windows && _mediaEncoder.SupportsHwaccel("d3d11va") => DecoderBackend.D3d11,
                HardwareAccelerationType.qsv or HardwareAccelerationType.vaapi when linux && IsVaapiSupported(state) => DecoderBackend.Vaapi,
                HardwareAccelerationType.nvenc when (windows || linux) && IsCudaFullSupported() => DecoderBackend.Cuda,
                HardwareAccelerationType.videotoolbox when OperatingSystem.IsMacOS() && _mediaEncoder.SupportsHwaccel("videotoolbox")
                    && (codec != "av1" || _mediaEncoder.IsVideoToolboxAv1DecodeAvailable) => DecoderBackend.VideoToolbox,
                HardwareAccelerationType.rkmpp when linux && SupportsRkmppScale(state, 16) && IsRkmppFullSupported() => DecoderBackend.Rkmpp,
                _ => DecoderBackend.Software
            };
        }

        private static bool SupportsRkmppScale(EncodingJobInfo state, int limit)
        {
            return CaptureGeometry(state, false, state.BaseRequest.MaxHeight).SupportsRatio(limit);
        }

        /// <summary>
        /// Gets the number of threads.
        /// </summary>
        /// <param name="state">Encoding state.</param>
        /// <param name="encodingOptions">Encoding options.</param>
        /// <param name="outputVideoCodec">Video codec to use.</param>
        /// <returns>Number of threads.</returns>
#nullable enable
        public static int GetNumberOfThreads(EncodingJobInfo? state, EncodingOptions encodingOptions, string? outputVideoCodec)
        {
            var threads = state?.BaseRequest.CpuCoreLimit ?? encodingOptions.EncodingThreadCount;

            if (threads <= 0)
            {
                // Automatically set thread count
                return 0;
            }

            return Math.Min(threads, Environment.ProcessorCount);
        }

#nullable disable
        public void AttachMediaSourceInfo(
            EncodingJobInfo state,
            EncodingOptions encodingOptions,
            MediaSourceInfo mediaSource,
            string requestedUrl)
        {
            ArgumentNullException.ThrowIfNull(state);

            ArgumentNullException.ThrowIfNull(mediaSource);

            var path = mediaSource.Path;
            var protocol = mediaSource.Protocol;

            if (!string.IsNullOrEmpty(mediaSource.EncoderPath) && mediaSource.EncoderProtocol.HasValue)
            {
                path = mediaSource.EncoderPath;
                protocol = mediaSource.EncoderProtocol.Value;
            }

            state.MediaPath = path;
            state.InputProtocol = protocol;
            state.InputContainer = mediaSource.Container;
            state.RunTimeTicks = mediaSource.RunTimeTicks;
            state.RemoteHttpHeaders = mediaSource.RequiredHttpHeaders;

            state.IsoType = mediaSource.IsoType;

            if (mediaSource.Timestamp.HasValue)
            {
                state.InputTimestamp = mediaSource.Timestamp.Value;
            }

            state.RunTimeTicks = mediaSource.RunTimeTicks;
            state.RemoteHttpHeaders = mediaSource.RequiredHttpHeaders;
            state.ReadInputAtNativeFramerate = mediaSource.ReadAtNativeFramerate;

            if ((state.ReadInputAtNativeFramerate && !state.IsSegmentedLiveStream)
                || (mediaSource.Protocol == MediaProtocol.File
                && string.Equals(mediaSource.Container, "wtv", StringComparison.OrdinalIgnoreCase)))
            {
                state.InputVideoSync = "-1";
                state.InputAudioSync = "1";
            }

            if (string.Equals(mediaSource.Container, "wma", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mediaSource.Container, "asf", StringComparison.OrdinalIgnoreCase))
            {
                // Seeing some stuttering when transcoding wma to audio-only HLS
                state.InputAudioSync = "1";
            }

            var mediaStreams = mediaSource.MediaStreams;

            if (state.IsVideoRequest)
            {
                var videoRequest = state.BaseRequest;

                if (string.IsNullOrEmpty(videoRequest.VideoCodec))
                {
                    if (string.IsNullOrEmpty(requestedUrl))
                    {
                        requestedUrl = "test." + videoRequest.Container;
                    }

                    videoRequest.VideoCodec = InferVideoCodec(requestedUrl);
                }

                state.VideoStream = StreamMapping.Select(mediaStreams, videoRequest.VideoStreamIndex, MediaStreamType.Video);
                state.SubtitleStream = StreamMapping.Select(mediaStreams, videoRequest.SubtitleStreamIndex, MediaStreamType.Subtitle, false);
                state.SubtitleDeliveryMethod = videoRequest.SubtitleMethod;
                state.AudioStream = StreamMapping.Select(mediaStreams, videoRequest.AudioStreamIndex, MediaStreamType.Audio);

                if (state.SubtitleStream is not null && !state.SubtitleStream.IsExternal)
                {
                    state.InternalSubtitleStreamOffset = mediaStreams.Where(i => i.Type == MediaStreamType.Subtitle && !i.IsExternal).ToList().IndexOf(state.SubtitleStream);
                }

                EnforceResolutionLimit(state);

                NormalizeSubtitleEmbed(state);
            }
            else
            {
                state.AudioStream = StreamMapping.Select(mediaStreams, null, MediaStreamType.Audio, true);
            }

            state.MediaSource = mediaSource;

            var request = state.BaseRequest;
            var supportedAudioCodecs = state.SupportedAudioCodecs;
            if (request is not null && supportedAudioCodecs is not null && supportedAudioCodecs.Length > 0)
            {
                var supportedAudioCodecsList = supportedAudioCodecs.ToList();

                ShiftAudioCodecsIfNeeded(supportedAudioCodecsList, state.AudioStream);

                state.SupportedAudioCodecs = supportedAudioCodecsList.ToArray();

                request.AudioCodec = state.SupportedAudioCodecs.FirstOrDefault(_mediaEncoder.CanEncodeToAudioCodec)
                    ?? state.SupportedAudioCodecs.FirstOrDefault();
            }

            var supportedVideoCodecs = state.SupportedVideoCodecs;
            if (request is not null && supportedVideoCodecs is not null && supportedVideoCodecs.Length > 0)
            {
                var supportedVideoCodecsList = supportedVideoCodecs.ToList();

                ShiftVideoCodecsIfNeeded(supportedVideoCodecsList, encodingOptions);

                state.SupportedVideoCodecs = supportedVideoCodecsList.ToArray();

                request.VideoCodec = state.SupportedVideoCodecs.FirstOrDefault();
            }
        }

        private void ShiftAudioCodecsIfNeeded(List<string> audioCodecs, MediaStream audioStream)
        {
            // No need to shift if there is only one supported audio codec.
            if (audioCodecs.Count < 2)
            {
                return;
            }

            var inputChannels = audioStream is null ? 6 : audioStream.Channels ?? 6;
            var shiftAudioCodecs = new List<string>();
            if (inputChannels >= 6)
            {
                // DTS and TrueHD are not supported by HLS
                // Keep them in the supported codecs list, but shift them to the end of the list so that if transcoding happens, another codec is used
                shiftAudioCodecs.Add("dts");
                shiftAudioCodecs.Add("truehd");
            }
            else
            {
                // Transcoding to 2ch ac3 or eac3 almost always causes a playback failure
                // Keep them in the supported codecs list, but shift them to the end of the list so that if transcoding happens, another codec is used
                shiftAudioCodecs.Add("ac3");
                shiftAudioCodecs.Add("eac3");
            }

            if (audioCodecs.All(i => shiftAudioCodecs.Contains(i, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            while (shiftAudioCodecs.Contains(audioCodecs[0], StringComparison.OrdinalIgnoreCase))
            {
                var removed = audioCodecs[0];
                audioCodecs.RemoveAt(0);
                audioCodecs.Add(removed);
            }
        }

        private void ShiftVideoCodecsIfNeeded(List<string> videoCodecs, EncodingOptions encodingOptions)
        {
            // No need to shift if there is only one supported video codec.
            if (videoCodecs.Count < 2)
            {
                return;
            }

            // Shift codecs to the end of list if it's not allowed.
            var shiftVideoCodecs = new List<string>();
            if (!encodingOptions.AllowHevcEncoding)
            {
                shiftVideoCodecs.Add("hevc");
                shiftVideoCodecs.Add("h265");
            }

            if (!encodingOptions.AllowAv1Encoding)
            {
                shiftVideoCodecs.Add("av1");
            }

            if (videoCodecs.All(i => shiftVideoCodecs.Contains(i, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            while (shiftVideoCodecs.Contains(videoCodecs[0], StringComparison.OrdinalIgnoreCase))
            {
                var removed = videoCodecs[0];
                videoCodecs.RemoveAt(0);
                videoCodecs.Add(removed);
            }
        }

        private void NormalizeSubtitleEmbed(EncodingJobInfo state)
        {
            if (state.SubtitleStream is null || state.SubtitleDeliveryMethod != SubtitleDeliveryMethod.Embed)
            {
                return;
            }

            // This is tricky to remux in, after converting to dvdsub it's not positioned correctly
            // Therefore, let's just burn it in
            if (string.Equals(state.SubtitleStream.Codec, "DVBSUB", StringComparison.OrdinalIgnoreCase))
            {
                state.SubtitleDeliveryMethod = SubtitleDeliveryMethod.Encode;
            }
        }

        public static bool IsCopyCodec(string codec)
        {
            return string.Equals(codec, "copy", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool ShouldEncodeSubtitle(EncodingJobInfo state)
        {
            return state.SubtitleDeliveryMethod == SubtitleDeliveryMethod.Encode
                   || (state.BaseRequest.AlwaysBurnInSubtitleWhenTranscoding && !IsCopyCodec(state.OutputVideoCodec));
        }

        internal static bool NeedsExternalSubtitleMuxing(EncodingJobInfo state)
        {
            return state.SubtitleStream is not null
                && state.SubtitleStream.IsExternal
                && (state.SubtitleDeliveryMethod == SubtitleDeliveryMethod.Embed
                    || (ShouldEncodeSubtitle(state) && !state.SubtitleStream.IsTextSubtitleStream));
        }

        public static string GetVideoSyncOption(string videoSync, Version encoderVersion)
        {
            if (string.IsNullOrEmpty(videoSync))
            {
                return string.Empty;
            }

            if (encoderVersion >= new Version(5, 1))
            {
                if (int.TryParse(videoSync, CultureInfo.InvariantCulture, out var vsync))
                {
                    return vsync switch
                    {
                        -1 => " -fps_mode auto",
                        0 => " -fps_mode passthrough",
                        1 => " -fps_mode cfr",
                        2 => " -fps_mode vfr",
                        _ => string.Empty
                    };
                }

                return string.Empty;
            }

            // -vsync is deprecated in FFmpeg 5.1 and will be removed in the future.
            return $" -vsync {videoSync}";
        }
    }
}
