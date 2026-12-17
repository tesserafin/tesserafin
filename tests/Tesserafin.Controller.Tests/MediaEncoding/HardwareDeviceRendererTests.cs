using System;
using System.IO;
using System.Linq;
using Moq;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public sealed class HardwareDeviceRendererTests
{
    [Theory]
    [InlineData(true, "-init_hw_device vaapi=va:,vendor_id=0x8086,driver=iHD -init_hw_device qsv=qs@va -filter_hw_device qs")]
    [InlineData(false, "-init_hw_device vaapi=va:,kernel_driver=i915,driver=iHD -init_hw_device qsv=qs@va -filter_hw_device qs")]
    public void QsvLinux_ChoosesIntelDiscoveryByFfmpegVersion(bool vendorId, string expected)
    {
        var plan = new HardwareDevicePlan.QsvLinux(null, vendorId, false);
        Assert.Equal(expected, HardwareDeviceRenderer.Render(plan, default).ArgumentLine);
    }

    [Fact]
    public void QsvLinux_TrialAndPlaybackDeriveFromTheConfiguredNode()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux derives QSV from VAAPI.");
        var node = Path.GetTempFileName();
        try
        {
            var (helper, state, options, encoder) = VaapiPipelineCharacterizationTests.Create(new("qsv", Hardware: false));
            options.HardwareAccelerationType = HardwareAccelerationType.qsv;
            options.EnableHardwareEncoding = true;
            options.QsvDevice = node;
            state.OutputVideoCodec = "h265";
            encoder.Setup(x => x.SupportsHwaccel("qsv")).Returns(true);
            encoder.Setup(x => x.SupportsEncoder("hevc_qsv")).Returns(true);
            var expected = $"-init_hw_device vaapi=va:{node},driver=iHD -init_hw_device qsv=qs@va";
            var probe = HardwareBackendCatalog.CandidatesInPriorityOrder.Single(c => c.Type == HardwareAccelerationType.qsv);
            Assert.Contains(expected, probe.BuildTrialEncodeArguments(options), StringComparison.Ordinal);
            Assert.Equal(expected + " -filter_hw_device qs", helper.Hardware.Plan(state, options).HardwareArguments.ArgumentLine);
        }
        finally
        {
            File.Delete(node);
        }
    }

    [Theory]
    [InlineData(null, ",vendor=0x8086")]
    [InlineData(0, "0")]
    [InlineData(2, "2")]
    public void QsvWindows_SelectsAdapterAndDerivesBothDevices(int? index, string adapter)
    {
        var plan = new HardwareDevicePlan.QsvWindows(index, true);
        var devices = $"-init_hw_device d3d11va=dx11:{adapter} -init_hw_device qsv=qs@dx11 -init_hw_device opencl=ocl@dx11";
        Assert.Equal(devices + " -filter_hw_device ocl", HardwareDeviceRenderer.Render(plan, default).ArgumentLine);
        var input = new HardwareDecoderPlan { Backend = DecoderBackend.D3d11 };
        Assert.Equal(devices + " -filter_hw_device qs -hwaccel d3d11va -threads 2", HardwareDeviceRenderer.Render(plan, input).ArgumentLine);
    }

    [Fact]
    public void Vaapi_DecoderAloneRequiresDeviceAndCopyDoesNot()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "VAAPI is available on Linux.");
        var (helper, state, options, _) = VaapiPipelineCharacterizationTests.Create(new("decode-only", Driver: "i965"));
        options.EnableHardwareEncoding = false;
        options.VaapiDevice = string.Empty;
        state.OutputVideoCodec = "h264";
        Assert.Equal("libx264", helper.GetVideoEncoder(state, options));
        var input = helper.Hardware.Plan(state, options).HardwareArguments;
        Assert.StartsWith("-init_hw_device vaapi=va:,driver=i965 -hwaccel vaapi", input.ArgumentLine, StringComparison.Ordinal);
        Assert.Equal("i965", input.EnvironmentVariables["LIBVA_DRIVER_NAME"]);
        state.OutputVideoCodec = "copy";
        Assert.Equal(FfmpegArguments.Empty, helper.Hardware.Plan(state, options).HardwareArguments);
    }

    [Fact]
    public void Vaapi_UnavailableEncoderAndDisabledDecoderLeaveNoDriverEnvironment()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "VAAPI is available on Linux.");
        var (helper, state, options, encoder) = VaapiPipelineCharacterizationTests.Create(new("software", Driver: "amd", Hardware: false));
        options.EnableHardwareEncoding = true;
        state.OutputVideoCodec = "av1";
        encoder.Setup(x => x.SupportsEncoder("av1_vaapi")).Returns(false);
        Assert.Equal("libsvtav1", helper.GetVideoEncoder(state, options));
        Assert.Equal(FfmpegArguments.Empty, helper.Hardware.Plan(state, options).HardwareArguments);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Extraction_UsesTheSameEncoderDecisionForDevicesAndOutput(bool decode, bool encode)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "VAAPI is available on Linux.");
        var (helper, state, options, encoder) = VaapiPipelineCharacterizationTests.Create(new("images", Driver: "intel", Hardware: decode));
        options.EnableHardwareEncoding = true;
        state.OutputVideoCodec = "mjpeg";
        state.EncoderUsage = VideoEncoderUsage.ImageExtraction;
        encoder.Setup(x => x.SupportsEncoder("mjpeg_vaapi")).Returns(true);
        var (input, selected) = helper.BuildInput(state, options, encode);
        Assert.Equal(encode ? "mjpeg_vaapi" : "mjpeg", selected.Encoder);
        Assert.Equal(decode || encode, input.ArgumentLine.Contains("-init_hw_device vaapi=", StringComparison.Ordinal));
        Assert.Equal(decode, input.ArgumentLine.Contains("-hwaccel vaapi", StringComparison.Ordinal));
        encoder.Verify(x => x.SupportsEncoder("mjpeg_vaapi"), encode ? Times.Once() : Times.Never());
        Assert.True(options.EnableHardwareEncoding);
    }

    [Fact]
    public void ProgressiveCommand_ResolvesHardwareEncoderOnce()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "VAAPI is available on Linux.");
        var (helper, state, options, encoder) = VaapiPipelineCharacterizationTests.Create(new("progressive", Hardware: false));
        encoder.Setup(x => x.EncoderPath).Returns("ffmpeg");
        encoder.SetupSequence(x => x.SupportsEncoder("h264_vaapi")).Returns(true).Returns(false);
        state.OutputVideoCodec = "h264";
        state.OutputFilePath = "/output/movie.mp4";
        options.EnableHardwareEncoding = true;
        var command = new FfmpegCommandAssembler(helper, encoder.Object, Microsoft.Extensions.Logging.Abstractions.NullLogger<FfmpegCommandAssembler>.Instance).BuildProgressiveVideo(state, options);
        Assert.Contains("-init_hw_device vaapi=", command.ArgumentLine, StringComparison.Ordinal);
        Assert.Contains("h264_vaapi", command.ArgumentLine, StringComparison.Ordinal);
        encoder.Verify(x => x.SupportsEncoder("h264_vaapi"), Times.Once());
    }

    [Fact]
    public void Diagnostics_DoNotTreatEveryUnderscoreAsHardware()
    {
        var (helper, state, options, _) = VaapiPipelineCharacterizationTests.Create(new("explicit"));
        state.OutputVideoCodec = "wrapped_avframe";
        Assert.False(TranscodePlanner.CreatePlan(helper, state, options).IsHardwareEncoder);
    }

    [Fact]
    public void Amd_DerivesVaapiAndVulkanFromTheSameDrmDevice()
    {
        var plan = new HardwareDevicePlan.AmdVulkan("/dev/dri/renderD129");
        var args = HardwareDeviceRenderer.Render(plan, default);
        Assert.Equal("-init_hw_device drm=dr:/dev/dri/renderD129 -init_hw_device vaapi=va@dr -init_hw_device vulkan=vk@dr -filter_hw_device vk", args.ArgumentLine);
        Assert.Equal("noefc", args.EnvironmentVariables["AMD_DEBUG"]);
    }

    [Fact]
    public void Vaapi_OpenClUsesTheSelectedDriver()
    {
        static string Render(HardwareDevicePlan.VaapiDriver driver) =>
            HardwareDeviceRenderer.Render(new HardwareDevicePlan.Vaapi("/node", driver, true), default).ArgumentLine;

        Assert.Equal("-init_hw_device vaapi=va:/node,driver=iHD -init_hw_device opencl=ocl@va -filter_hw_device ocl", Render(HardwareDevicePlan.VaapiDriver.IntelIhd));
        Assert.Equal("-init_hw_device vaapi=va:/node -init_hw_device opencl=ocl:.0,device_vendor=\"Advanced Micro Devices\" -filter_hw_device ocl", Render(HardwareDevicePlan.VaapiDriver.Amd));
        Assert.Equal("-init_hw_device vaapi=va:/node -init_hw_device opencl=ocl:0.0 -filter_hw_device ocl", Render(HardwareDevicePlan.VaapiDriver.Other));
    }

    [Fact]
    public void BackendDevices_PrecedeFiltersAndDecoding()
    {
        static string Render(HardwareDevicePlan plan) => HardwareDeviceRenderer.Render(plan, default).ArgumentLine;

        var cuda = HardwareDeviceRenderer.Render(new HardwareDevicePlan.Cuda(), new HardwareDecoderPlan { Backend = DecoderBackend.Cuda });
        Assert.Equal("-init_hw_device cuda=cu:0 -filter_hw_device cu -hwaccel cuda", cuda.ArgumentLine);
        Assert.Equal("-init_hw_device d3d11va=dx11:,vendor=0x1002 -init_hw_device opencl=ocl@dx11 -filter_hw_device ocl", Render(new HardwareDevicePlan.Amf(true)));
        Assert.Equal("-init_hw_device rkmpp=rk -init_hw_device opencl=ocl@rk -filter_hw_device ocl", Render(new HardwareDevicePlan.Rkmpp(true)));
        Assert.Equal("-init_hw_device videotoolbox=vt", Render(new HardwareDevicePlan.VideoToolbox()));
    }
}
