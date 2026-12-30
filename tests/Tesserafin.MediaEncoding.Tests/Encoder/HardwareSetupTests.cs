using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.IO;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.MediaEncoding.Encoder;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;
using Xunit;

namespace Tesserafin.MediaEncoding.Tests.Encoder;

public sealed class HardwareSetupTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("hardware-setup-").FullName;
    private readonly Mock<IServerConfigurationManager> _configuration = new();
    private readonly Mock<IMediaEncoder> _encoder = new();
    private readonly Mock<IFfmpegProcessRunner> _processes = new();
    private readonly ConcurrentBag<string> _commands = [];
    private EncodingOptions _options = new() { HardwareAccelerationType = HardwareAccelerationType.vaapi };

    public HardwareSetupTests()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "VA-API requires Linux");
        _configuration.Setup(x => x.GetConfiguration("encoding")).Returns(() => _options);
        _encoder.SetupProperty(x => x.HardwareVideo);
        _encoder.SetupGet(x => x.EncoderPath).Returns("/usr/bin/ffmpeg");
        _encoder.SetupGet(x => x.EncoderVersion).Returns(new Version(7, 1, 4));
        _encoder.SetupGet(x => x.IsVaapiDeviceInteliHD).Returns(true);
        _encoder.Setup(x => x.SupportsHwaccel(It.IsAny<string>())).Returns(true);
        _encoder.Setup(x => x.SupportsEncoder(It.IsAny<string>())).Returns(true);
        _encoder.Setup(x => x.SupportsFilter(It.IsAny<string>())).Returns(true);
        _encoder.Setup(x => x.SupportsFilterWithOption(It.IsAny<FilterOptionType>())).Returns(true);
        _encoder.Setup(x => x.GetInputPathArgument(It.IsAny<EncodingJobInfo>())).Returns((EncodingJobInfo state) => $"file:\"{state.MediaPath}\"");

        // A card that decodes no AV1, encodes none, and whose OpenCL does not open.
        _processes.Setup(x => x.RunProbeAsync(It.IsAny<FfmpegCommand>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>(), null))
            .ReturnsAsync((FfmpegCommand command, TimeSpan _, CancellationToken _, string? _) =>
            {
                var line = command.ArgumentLine;
                _commands.Add(line);
                var sample = line.Split('"').Single(part => part.EndsWith(".mkv", StringComparison.Ordinal));
                Assert.True(new FileInfo(sample).Length > 0);
                return line.Contains("hevc-10.mkv", StringComparison.Ordinal) ? new FfmpegProcessResult(null, string.Empty, string.Empty, true)
                    : new FfmpegProcessResult(line.Contains("av1", StringComparison.Ordinal) || line.Contains("opencl", StringComparison.Ordinal) ? 1 : 0, string.Empty, string.Empty, false);
            });
    }

    public void Dispose() => Directory.Delete(_directory, true);

    [Fact]
    public async Task TheEncoderLearnsWhatTheCardWasSeenToDo()
    {
        using var setup = Create();

        await setup.StartAsync();

        var card = _encoder.Object.HardwareVideo;
        Assert.True(card.CanDecode("h264", "yuv420p"));
        Assert.True(card.CanEncode("hevc"));
        Assert.False(card.CanDecode("av1", "yuv420p"));
        Assert.False(card.CanEncode("av1"));
        Assert.False(card.CanDecode("hevc", "yuv420p10le")); // the trial did not end in time
        Assert.False(card.ToneMapping.Gpu);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_directory)); // the samples are gone
    }

    [Theory]
    [InlineData(HardwareAccelerationType.none, true)]
    [InlineData(HardwareAccelerationType.vaapi, false)]
    public async Task ACardThatIsNotUsedIsLeftAlone(HardwareAccelerationType type, bool enabled)
    {
        _options = new EncodingOptions { HardwareAccelerationType = type, EnableHardwareEncoding = enabled };
        _encoder.Object.HardwareVideo = HardwareVideoSupport.Everything;
        using var setup = Create();

        await setup.StartAsync();

        Assert.Empty(_commands);
        Assert.Equal(default, _encoder.Object.HardwareVideo);
    }

    [Fact]
    public async Task ANewSettingOfTheCardActsAtOnce_AndTheOthersDoNotTryItAgain()
    {
        var token = TestContext.Current.CancellationToken;
        using var setup = Create();
        await setup.StartAsync();
        _commands.Clear();

        _options = new EncodingOptions { HardwareAccelerationType = HardwareAccelerationType.vaapi, H264Crf = 20 };
        await setup.ApplyAsync(token);
        Assert.Empty(_commands);
        _encoder.Verify(x => x.SelectHardware(), Times.Never);

        _options = new EncodingOptions { HardwareAccelerationType = HardwareAccelerationType.vaapi, EnableHardwareEncoding = false };
        await setup.ApplyAsync(token);
        Assert.Equal(default, _encoder.Object.HardwareVideo);

        // The choice is written back into the settings: that does not start another one.
        _encoder.Setup(x => x.SelectHardware()).Callback(() => _options.HardwareAccelerationType = HardwareAccelerationType.vaapi);
        _options = new EncodingOptions { HardwareAccelerationType = HardwareAccelerationType.none };
        await setup.ApplyAsync(token);
        await setup.ApplyAsync(token);
        Assert.True(_encoder.Object.HardwareVideo.CanDecode("h264", "yuv420p"));
        _encoder.Verify(x => x.SelectHardware(), Times.Exactly(2));
    }

    [Fact]
    public async Task SavingTheSettingsIsWhatStartsIt()
    {
        using var setup = Create();
        await setup.StartAsync();
        var chosen = new TaskCompletionSource();
        _encoder.Setup(x => x.SelectHardware()).Callback(chosen.SetResult);

        _options = new EncodingOptions { HardwareAccelerationType = HardwareAccelerationType.vaapi, VaapiDevice = "/dev/dri/renderD129" };
        _configuration.Raise(x => x.NamedConfigurationUpdated += null, new ConfigurationUpdateEventArgs("network", _options));
        _configuration.Raise(x => x.NamedConfigurationUpdated += null, new ConfigurationUpdateEventArgs("encoding", _options));

        await chosen.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task SettingsSavedDuringTheFirstTrialsAreTriedAfterThem()
    {
        using var setup = Create();
        var chosen = new TaskCompletionSource();
        _encoder.Setup(x => x.SelectHardware()).Callback(chosen.SetResult);
        var saved = 0;
        _processes.Setup(x => x.RunProbeAsync(It.IsAny<FfmpegCommand>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>(), null))
            .ReturnsAsync(() =>
            {
                if (Interlocked.Exchange(ref saved, 1) == 0)
                {
                    _options = new EncodingOptions { HardwareAccelerationType = HardwareAccelerationType.vaapi, VaapiDevice = "/dev/dri/renderD129" };
                    _configuration.Raise(x => x.NamedConfigurationUpdated += null, new ConfigurationUpdateEventArgs("encoding", _options));
                }

                return new FfmpegProcessResult(0, string.Empty, string.Empty, false);
            });

        await setup.StartAsync();

        await chosen.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task StoppingDuringTheFirstTrialsCancelsThem()
    {
        var setup = Create();
        _processes.Setup(x => x.RunProbeAsync(It.IsAny<FfmpegCommand>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>(), null))
            .Returns(async (FfmpegCommand _, TimeSpan _, CancellationToken token, string? _) =>
            {
                setup.Dispose();
                await Task.Delay(Timeout.Infinite, token);
                return new FfmpegProcessResult(0, string.Empty, string.Empty, false);
            });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(setup.StartAsync);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task SamplesThatCannotBeDeletedDoNotUndoTheTrials()
    {
        Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root deletes from a read-only folder");
        using var setup = Create();
        var locked = string.Empty;
        _processes.Setup(x => x.RunProbeAsync(It.IsAny<FfmpegCommand>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>(), null))
            .ReturnsAsync((FfmpegCommand command, TimeSpan _, CancellationToken _, string? _) =>
            {
                locked = Path.GetDirectoryName(command.ArgumentLine.Split('"').Single(part => part.EndsWith(".mkv", StringComparison.Ordinal)))!;
                File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                return new FfmpegProcessResult(0, string.Empty, string.Empty, false);
            });

        await setup.StartAsync();

        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Assert.True(_encoder.Object.HardwareVideo.CanDecode("h264", "yuv420p"));
    }

    private HardwareSetup Create()
    {
        var paths = new Mock<IApplicationPaths>();
        paths.SetupGet(x => x.TempDirectory).Returns(_directory);
        var helper = new EncodingHelper(paths.Object, _encoder.Object, Mock.Of<ISubtitleEncoder>(), Mock.Of<IConfiguration>(), _configuration.Object, Mock.Of<IPathManager>());
        var runner = new HardwareTrialRunner(_encoder.Object, helper, _processes.Object, paths.Object, NullLogger<HardwareTrialRunner>.Instance);
        return new HardwareSetup(_configuration.Object, _encoder.Object, runner, NullLogger<HardwareSetup>.Instance);
    }
}
