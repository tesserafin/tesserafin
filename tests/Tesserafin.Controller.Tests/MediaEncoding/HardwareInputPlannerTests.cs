using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Moq;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public sealed class HardwareInputPlannerTests
{
    [Fact]
    public void Qsv_StartupAndPlaybackUseTheSameFallbackNodeWithoutOverridingAnExplicitPath()
    {
        var node = Path.GetTempFileName();
        try
        {
            var (planner, state, options) = Create(HardwareAccelerationType.qsv, OSPlatform.Linux);
            options.VaapiDevice = node;
            options.QsvDevice = string.Empty;
            var candidate = HardwareBackendCatalog.CandidatesInPriorityOrder.Single(c => c.Type == HardwareAccelerationType.qsv);
            var expected = $"-init_hw_device vaapi=va:{node},driver=iHD -init_hw_device qsv=qs@va";

            Assert.Contains(expected, candidate.BuildTrialEncodeArguments(options), StringComparison.Ordinal);
            var plan = planner.Plan(state, options);
            Assert.StartsWith(expected, plan.HardwareArguments.ArgumentLine, StringComparison.Ordinal);

            options.QsvDevice = node + ".missing";
            Assert.Null(candidate.BuildTrialEncodeArguments(options));
            Assert.Null(Assert.IsType<HardwareDevicePlan.QsvLinux>(planner.Plan(state, options).Device).RenderNode);
            Assert.Equal(node, Assert.IsType<HardwareDevicePlan.QsvLinux>(plan.Device).RenderNode);
        }
        finally
        {
            File.Delete(node);
        }
    }

    [Theory]
    [InlineData(HardwareAccelerationType.amf, "windows", "-init_hw_device d3d11va=dx11:,vendor=0x1002")]
    [InlineData(HardwareAccelerationType.nvenc, "linux", "-init_hw_device cuda=cu:0")]
    [InlineData(HardwareAccelerationType.rkmpp, "linux", "-init_hw_device rkmpp=rk")]
    [InlineData(HardwareAccelerationType.videotoolbox, "osx", "-init_hw_device videotoolbox=vt")]
    public void TrialAndPlaybackInitializeTheSameDevice(HardwareAccelerationType backend, string platform, string expected)
    {
        var (planner, state, options) = Create(backend, OSPlatform.Create(platform.ToUpperInvariant()));
        var candidate = HardwareBackendCatalog.CandidatesInPriorityOrder.Single(c => c.Type == backend);
        var trial = candidate.BuildTrialEncodeArguments(options);

        Assert.StartsWith("-hide_banner " + expected + " -f lavfi", trial, StringComparison.Ordinal);
        Assert.StartsWith(expected, planner.Plan(state, options).HardwareArguments.ArgumentLine, StringComparison.Ordinal);
    }

    [Fact]
    public void Qsv_FilterAndQualityStagesReuseTheDecoderSelectedForInput()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsWindows(), "QSV requires Linux or Windows.");
        var (helper, state, options, encoder) = QsvPipelineCharacterizationTests.Create(new("retained", Decoder: "qsv"));
        state.OutputVideoCodec = "h264";
        options.EnableHardwareEncoding = true;
        encoder.Setup(x => x.SupportsEncoder("h264_qsv")).Returns(true);
        var (input, video) = helper.BuildInput(state, options);

        Assert.Equal(DecoderBackend.Qsv, video.Decoder.Backend);
        Assert.Contains("-hwaccel qsv", input.ArgumentLine, StringComparison.Ordinal);
        var before = helper.GetVideoProcessingFilterParam(state, options, video);
        Assert.NotEmpty(before);

        options.HardwareDecodingCodecs = [];
        Assert.Equal(before, helper.GetVideoProcessingFilterParam(state, options, video));
        _ = helper.GetVideoQualityParam(state, video, options);
        encoder.Verify(x => x.SupportsDecoder("hevc_qsv"), Times.Once);
        Assert.True(helper.Hardware.Plan(state, options).Decoder.IsSoftware);
    }

    [Theory]
    [InlineData(false, "h264")]
    [InlineData(true, "copy")]
    public void AudioAndCopy_SkipAllHardwareProbes(bool videoRequest, string codec)
    {
        var encoder = new Mock<IMediaEncoder>(MockBehavior.Strict);
        var planner = new HardwareInputPlanner(encoder.Object, VideoPipelineCapabilities.Current(encoder.Object));
        var state = EncodingHelperHevcMain10Tests.State(null, null);
        state.IsVideoRequest = videoRequest;
        state.OutputVideoCodec = codec;
        var options = new EncodingOptions { HardwareAccelerationType = HardwareAccelerationType.qsv, EnableHardwareEncoding = true };

        var plan = planner.Plan(state, options);

        Assert.Equal("copy", plan.Encoder);
        Assert.True(plan.Decoder.IsSoftware);
        Assert.Null(plan.Device);
        Assert.Equal(FfmpegArguments.Empty, plan.HardwareArguments);
        encoder.VerifyNoOtherCalls();
    }

    private static (HardwareInputPlanner Planner, EncodingJobInfo State, EncodingOptions Options) Create(HardwareAccelerationType backend, OSPlatform platform)
    {
        var encoder = new Mock<IMediaEncoder>();
        encoder.SetupGet(x => x.EncoderVersion).Returns(new Version(7, 1, 1));
        encoder.Setup(x => x.SupportsHwaccel(It.IsAny<string>())).Returns(true);
        encoder.Setup(x => x.SupportsEncoder(It.IsAny<string>())).Returns(true);
        encoder.Setup(x => x.SupportsFilter(It.IsAny<string>())).Returns(true);
        encoder.Setup(x => x.SupportsFilterWithOption(It.IsAny<FilterOptionType>())).Returns(true);
        var capabilities = new VideoPipelineCapabilities(encoder.Object, platform, new Version(6, 2), Architecture.X64);
        var state = EncodingHelperHevcMain10Tests.State(null, null);
        state.OutputVideoCodec = "h264";
        var options = new EncodingOptions
        {
            HardwareAccelerationType = backend,
            EnableHardwareEncoding = true,
            HardwareDecodingCodecs = []
        };
        return (new HardwareInputPlanner(encoder.Object, capabilities), state, options);
    }
}
