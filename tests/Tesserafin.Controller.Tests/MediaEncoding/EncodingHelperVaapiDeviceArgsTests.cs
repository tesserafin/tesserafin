using System;
using System.IO;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.IO;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Streaming;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Xunit;

using IConfiguration = Microsoft.Extensions.Configuration.IConfiguration;

namespace Tesserafin.Controller.Tests.MediaEncoding;

/// <summary>
/// #563: a VAAPI command opens the configured device whatever driver the startup probe found.
/// A command that encodes with <c>h264_vaapi</c> and opens no device cannot run
/// (<c>hwupload=derive_device=vaapi</c> needs one), and is not recognised as a hardware attempt.
/// </summary>
public sealed class EncodingHelperVaapiDeviceArgsTests : IDisposable
{
    private readonly string _device = Path.GetTempFileName();

    public void Dispose() => File.Delete(_device);

    [Fact]
    public void UnrecognisedVendor_OpensTheConfiguredDevice_AndHandsItToTheFilters()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "VAAPI device arguments are only emitted on Linux.");

        var helper = CreateHelper(out _);
        var options = new EncodingOptions { HardwareAccelerationType = HardwareAccelerationType.vaapi, EnableHardwareEncoding = true, VaapiDevice = _device };

        var args = helper.Hardware.Plan(BuildState(), options).HardwareArguments;

        Assert.Contains(FormattableString.Invariant($"-init_hw_device vaapi=va:{_device}"), args.ArgumentLine, StringComparison.Ordinal);
        Assert.EndsWith(" -filter_hw_device va", args.ArgumentLine, StringComparison.Ordinal);
    }

    [Fact]
    public void Amd_StillOpensTheConfiguredDevice()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "VAAPI device arguments are only emitted on Linux.");

        var helper = CreateHelper(out var mediaEncoder);
        mediaEncoder.Setup(m => m.IsVaapiDeviceAmd).Returns(true);
        var options = new EncodingOptions { HardwareAccelerationType = HardwareAccelerationType.vaapi, EnableHardwareEncoding = true, VaapiDevice = _device };

        var args = helper.Hardware.Plan(BuildState(), options).HardwareArguments;

        Assert.Contains(FormattableString.Invariant($"-init_hw_device vaapi=va:{_device}"), args.ArgumentLine, StringComparison.Ordinal);
        Assert.Equal("noefc", args.EnvironmentVariables["AMD_DEBUG"]);
    }

    private static EncodingJobInfo BuildState()
    {
        var video = new MediaStream { Index = 0, Type = MediaStreamType.Video, Codec = "mpeg2video", Width = 320, Height = 240 };

        return new EncodingJobInfo(TranscodingJobType.Hls)
        {
            MediaSource = new MediaSourceInfo
            {
                Container = "mkv",
                MediaStreams = [video],
                VideoType = VideoType.VideoFile,
            },
            VideoStream = video,
            VideoType = VideoType.VideoFile,
            BaseRequest = new VideoRequestDto(),
            IsVideoRequest = true,
            IsInputVideo = true,
            OutputVideoCodec = "h264",
        };
    }

    private static EncodingHelper CreateHelper(out Mock<IMediaEncoder> mediaEncoder)
    {
        mediaEncoder = new Mock<IMediaEncoder>();
        mediaEncoder.Setup(m => m.SupportsHwaccel("vaapi")).Returns(true);
        mediaEncoder.Setup(m => m.SupportsEncoder("h264_vaapi")).Returns(true);

        return new EncodingHelper(
            Mock.Of<IApplicationPaths>(),
            mediaEncoder.Object,
            Mock.Of<ISubtitleEncoder>(),
            Mock.Of<IConfiguration>(),
            Mock.Of<IConfigurationManager>(),
            Mock.Of<IPathManager>());
    }
}
