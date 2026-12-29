using System;
using System.Linq;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Model.Entities;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public sealed class HardwareTrialsTests
{
    [Fact]
    public void EveryTrialIsAPlaybackOnTheChosenCard()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "VA-API requires Linux");
        var (helper, _, options, encoder) = VaapiPipelineCharacterizationTests.Create(new("trials"));
        encoder.SetupGet(x => x.EncoderPath).Returns("/usr/bin/ffmpeg");
        encoder.Setup(x => x.GetInputPathArgument(Moq.It.IsAny<EncodingJobInfo>())).Returns((EncodingJobInfo state) => state.MediaPath);
        encoder.Setup(x => x.SupportsEncoder(Moq.It.IsAny<string>())).Returns(true);
        options.EnableHardwareEncoding = true;

        var trials = HardwareTrials.Codecs(helper, encoder.Object, options, "/samples");

        Assert.All(trials, trial => Assert.Contains("-init_hw_device vaapi=va:", trial.Command.ArgumentLine, StringComparison.Ordinal));
        Assert.All(trials, trial => Assert.Contains(" -xerror ", trial.Command.ArgumentLine, StringComparison.Ordinal));
        Assert.All(trials, trial => Assert.EndsWith(" -f null -", trial.Command.ArgumentLine, StringComparison.Ordinal));

        var decoding = trials.Single(trial => trial.Name == "hevc/yuv420p10le");
        Assert.Contains("-hwaccel vaapi", decoding.Command.ArgumentLine, StringComparison.Ordinal);
        Assert.Contains(" -i /samples/hevc-10.mkv ", decoding.Command.ArgumentLine, StringComparison.Ordinal);
        Assert.True(decoding.Proves.CanDecode("hevc", "yuv420p10le"));
        Assert.False(decoding.Proves.CanDecode("hevc", "yuv420p"));

        var encoding = trials.Single(trial => trial.Name == "to av1");
        Assert.Contains("-codec:v:0 av1_vaapi", encoding.Command.ArgumentLine, StringComparison.Ordinal);
        Assert.DoesNotContain("-hwaccel vaapi", encoding.Command.ArgumentLine, StringComparison.Ordinal);
        Assert.True(encoding.Proves.CanEncode("av1"));
        Assert.False(encoding.Proves.CanEncode("hevc"));
    }

    [Theory]
    [InlineData("intel", true, new[] { "tonemap_opencl", "tonemap_vaapi" })]
    [InlineData("amd", true, new[] { "libplacebo" })]
    [InlineData("amd", false, new[] { "tonemap_opencl" })]
    [InlineData("generic", true, new[] { "tonemap_opencl" })]
    public void OnlyTheToneMappersOfThatCardAreTried(string driver, bool interop, string[] expected)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "VA-API requires Linux");
        Assert.SkipUnless(driver != "amd" || Environment.OSVersion.Version >= new Version(5, 15), "AMD Vulkan requires kernel 5.15 or newer");
        var (helper, _, options, encoder) = VaapiPipelineCharacterizationTests.Create(new("tone", driver, Interop: interop));
        encoder.Setup(x => x.SupportsEncoder(Moq.It.IsAny<string>())).Returns(true);
        options.EnableHardwareEncoding = true;
        var proven = new HardwareVideoSupport { Inputs = ["hevc/yuv420p10le"] };

        var trials = HardwareTrials.ToneMapping(helper, encoder.Object, options, "/samples", proven);

        Assert.Equal(expected.Length, trials.Count);
        Assert.All(expected.Zip(trials), pair => Assert.Contains(pair.First, pair.Second.Command.ArgumentLine, StringComparison.Ordinal));
        Assert.All(trials, trial => Assert.True(trial.Proves.ToneMapping.Any));
    }

    [Fact]
    public void WithoutACardThereIsNothingToTry()
    {
        var (helper, _, options, encoder) = VaapiPipelineCharacterizationTests.Create(new("none"));
        options.HardwareAccelerationType = HardwareAccelerationType.none;

        Assert.Empty(HardwareTrials.Codecs(helper, encoder.Object, options, "/samples"));
        Assert.Empty(HardwareTrials.ToneMapping(helper, encoder.Object, options, "/samples", default));
    }
}
