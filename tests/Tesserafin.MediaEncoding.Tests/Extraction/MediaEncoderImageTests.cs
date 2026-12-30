using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.MediaEncoding.Encoder;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Drawing;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Model.Globalization;
using Tesserafin.Model.MediaInfo;
using Xunit;

namespace Tesserafin.MediaEncoding.Tests.Extraction;

public sealed class MediaEncoderImageTests
{
    [Fact]
    public async Task VideoImage_UsesRealFfmpeg_AndReturnsNonemptyJpeg()
    {
        using var context = FfmpegImageSchedulerTests.Context();
        var (source, video) = await Fixture(context);
        using var encoder = Encoder(context, context.Runner);

        var output = await encoder.ExtractVideoImage(source.Path, "matroska", source, video, null, TimeSpan.Zero, TestContext.Current.CancellationToken);
        var bytes = await File.ReadAllBytesAsync(output, TestContext.Current.CancellationToken);
        Assert.True(bytes.Length > 2);
        Assert.Equal(0xff, bytes[0]);
        Assert.Equal(0xd8, bytes[1]);
    }

    /// <summary>
    /// An attached cover comes out as it is, unless another format is asked for; a video track that holds
    /// pictures gives its first one.
    /// </summary>
    /// <param name="attached">Whether the image is attached, or a track of its own.</param>
    /// <param name="format">The format to write.</param>
    /// <returns>The test.</returns>
    [Theory]
    [InlineData(true, ImageFormat.Jpg)]
    [InlineData(true, ImageFormat.Png)]
    [InlineData(false, ImageFormat.Jpg)]
    public async Task EmbeddedImage_AttachedOrTrack_IsExtracted(bool attached, ImageFormat format)
    {
        using var context = FfmpegImageSchedulerTests.Context();
        var (film, _) = await Fixture(context, seconds: 20);
        var cover = Path.Combine(context.Root, "cover.jpg");
        var path = Path.Combine(context.Root, "with-cover.mkv");
        foreach (var command in new[]
        {
            $"-nostdin -y -f lavfi -i testsrc=size=60x90 -frames:v 1 \"{cover}\"",
            attached
                ? $"-nostdin -y -i \"{film.Path}\" -map 0 -c copy -attach \"{cover}\" -metadata:s:t mimetype=image/jpeg -metadata:s:t filename=cover.jpg \"{path}\""
                : $"-nostdin -y -i \"{film.Path}\" -i \"{cover}\" -map 0 -map 1 -c copy \"{path}\""
        })
        {
            var made = await context.Runner.RunProbeAsync(FfmpegCommand.FromArgumentLine("ffmpeg", command), TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Assert.True(made.ExitCode == 0, made.StandardError);
        }

        using var encoder = Encoder(context, context.Runner);
        var source = new MediaSourceInfo { Path = path, Protocol = MediaProtocol.File, Container = "mkv" };
        var stream = new MediaStream { Index = 1, Codec = "mjpeg", Type = MediaStreamType.EmbeddedImage, Width = 60, Height = 90 };

        var output = await encoder.ExtractVideoImage(path, "mkv", source, stream, 1, format, TestContext.Current.CancellationToken);

        var bytes = await File.ReadAllBytesAsync(output, TestContext.Current.CancellationToken);
        var png = format == ImageFormat.Png;
        Assert.Equal(png ? [0x89, (byte)'P'] : [0xff, 0xd8], bytes[..2]);
        if (attached && !png)
        {
            Assert.Equal(await File.ReadAllBytesAsync(cover, TestContext.Current.CancellationToken), bytes);
        }
    }

    [Fact]
    public async Task IntervalImages_UseRealSoftwareFfmpeg_AndReturnCompletedSequence()
    {
        using var context = FfmpegImageSchedulerTests.Context();
        var (source, video) = await Fixture(context);
        using var encoder = Encoder(context, context.Runner);
        var helper = new EncodingHelper(Mock.Of<IApplicationPaths>(), encoder, Mock.Of<ISubtitleEncoder>(), new ConfigurationBuilder().Build(), Mock.Of<Tesserafin.Common.Configuration.IConfigurationManager>(), context.Paths.Object);
        var directory = await encoder.ExtractVideoImagesOnInterval(source, video, 32, TimeSpan.FromSeconds(1), helper, TestContext.Current.CancellationToken);

        var images = Directory.GetFiles(directory, "*.jpg");
        Assert.True(images.Length >= 2);
        foreach (var image in images)
        {
            var bytes = await File.ReadAllBytesAsync(image, TestContext.Current.CancellationToken);
            Assert.True(bytes.Length > 2);
            Assert.Equal(0xff, bytes[0]);
            Assert.Equal(0xd8, bytes[1]);
        }
    }

    /// <summary>A film with one key frame a second is read by its key frames; one with a single key frame is read whole.</summary>
    /// <param name="keyFrameEvery">The number of pictures from one key frame to the next, at two a second.</param>
    /// <param name="interval">The seconds from one image to the next.</param>
    /// <param name="wholeFilm">Whether every picture has to be read.</param>
    /// <returns>The test.</returns>
    [Theory]
    [InlineData(2, 1, false)]
    [InlineData(600, 1, true)]
    [InlineData(2, 10, false)]
    [InlineData(24, 10, true)]
    [InlineData(600, 10, true)]
    public async Task IntervalImages_CoverTheWholeFilm_HoweverRareItsKeyFrames(int keyFrameEvery, int interval, bool wholeFilm)
    {
        using var context = FfmpegImageSchedulerTests.Context();
        var (source, video) = await Fixture(context, seconds: 20, keyFrameEvery);
        source.RunTimeTicks = TimeSpan.FromSeconds(20).Ticks;
        var logger = new Mock<ILogger<MediaEncoder>>();
        using var encoder = Encoder(context, context.Runner, logger.Object);
        var helper = new EncodingHelper(Mock.Of<IApplicationPaths>(), encoder, Mock.Of<ISubtitleEncoder>(), new ConfigurationBuilder().Build(), Mock.Of<Tesserafin.Common.Configuration.IConfigurationManager>(), context.Paths.Object);

        var directory = await encoder.ExtractVideoImagesOnInterval(source, video, 32, TimeSpan.FromSeconds(interval), helper, TestContext.Current.CancellationToken);

        Assert.InRange(Directory.GetFiles(directory, "*.jpg").Length, (20 / interval) - 1 + (interval / 10), (20 / interval) + 1);
        Assert.Equal(wholeFilm, logger.Invocations.Any(call => call.Arguments[2]?.ToString()?.Contains("reading every frame", StringComparison.Ordinal) == true));
        Assert.Single(Directory.GetDirectories(context.Root));
    }

    [Fact]
    public async Task Cancellation_DoesNotRetryIFrameAttempt()
    {
        using var context = FfmpegImageSchedulerTests.Context();
        using var cancellation = new CancellationTokenSource();
        var runner = new Mock<IFfmpegProcessRunner>();
        runner.Setup(r => r.RunImageAsync(It.IsAny<FfmpegCommand>(), It.IsAny<TimeSpan>(), It.IsAny<Func<bool>?>(), It.IsAny<System.Diagnostics.ProcessPriorityClass>(), It.IsAny<CancellationToken>()))
            .Returns(async (FfmpegCommand _, TimeSpan _, Func<bool>? _, System.Diagnostics.ProcessPriorityClass _, CancellationToken token) =>
            {
                await cancellation.CancelAsync();
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("cancellation did not reach the runner");
            });
        var logger = new Mock<ILogger<MediaEncoder>>();
        using var encoder = Encoder(context, runner.Object, logger.Object);
        var video = new MediaStream { Codec = "mpeg4", Type = MediaStreamType.Video, Width = 64, Height = 64 };
        var source = new MediaSourceInfo { Path = "movie.mkv", Protocol = MediaProtocol.File };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => encoder.ExtractVideoImage(source.Path, "matroska", source, video, null, TimeSpan.Zero, cancellation.Token));
        Assert.Single(runner.Invocations);
        Assert.DoesNotContain(logger.Invocations, invocation => invocation.Method.Name == "Log" && invocation.Arguments[0] is LogLevel.Warning);
        Assert.Empty(Directory.GetFiles(context.Root));
    }

    [Fact]
    public async Task DisposedEncoder_RejectsImageWorkWithoutRetry()
    {
        using var context = FfmpegImageSchedulerTests.Context();
        var runner = new Mock<IFfmpegProcessRunner>();
        var logger = new Mock<ILogger<MediaEncoder>>();
        var encoder = Encoder(context, runner.Object, logger.Object);
        encoder.Dispose();
        var video = new MediaStream { Codec = "mpeg4", Type = MediaStreamType.Video, Width = 64, Height = 64 };
        var source = new MediaSourceInfo { Path = "movie.mkv", Protocol = MediaProtocol.File };
        await Assert.ThrowsAsync<ObjectDisposedException>(() => encoder.ExtractVideoImage(source.Path, "matroska", source, video, null, TimeSpan.Zero, TestContext.Current.CancellationToken));
        Assert.Empty(runner.Invocations);
        Assert.DoesNotContain(logger.Invocations, invocation => invocation.Method.Name == "Log" && invocation.Arguments[0] is LogLevel.Warning);
    }

    internal static MediaEncoder Encoder(ExtractionTestContext context, IFfmpegProcessRunner runner, ILogger<MediaEncoder>? logger = null)
    {
        var configuration = new Mock<IServerConfigurationManager>();
        configuration.Setup(c => c.Configuration).Returns(new ServerConfiguration());
        configuration.Setup(c => c.GetConfiguration("encoding")).Returns(new EncodingOptions());
        configuration.Setup(c => c.ApplicationPaths).Returns(Mock.Of<IServerApplicationPaths>(p => p.TempDirectory == context.Root));
        var encoder = new MediaEncoder(logger ?? NullLogger<MediaEncoder>.Instance, configuration.Object, context.FileSystem.Object, Mock.Of<IBlurayExaminer>(), Mock.Of<ILocalizationManager>(), new ConfigurationBuilder().Build(), runner);
        // Startup probing is outside these tests: supply the already-selected binary/version.
        typeof(MediaEncoder).GetField("_ffmpegPath", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(encoder, "ffmpeg");
        typeof(MediaEncoder).GetField("_ffmpegVersion", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(encoder, new Version(7, 1));
        typeof(MediaEncoder).GetField("_ffprobePath", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(encoder, "ffprobe");
        return encoder;
    }

    private static async Task<(MediaSourceInfo Source, MediaStream Video)> Fixture(ExtractionTestContext context, int seconds = 2, int keyFrameEvery = 1)
    {
        var path = Path.Combine(context.Root, "movie.mkv");
        var result = await context.Runner.RunProbeAsync(FfmpegCommand.FromArgumentLine("ffmpeg", $"-nostdin -y -f lavfi -i color=size=64x64:rate=2:duration={seconds} -c:v mpeg4 -g {keyFrameEvery} \"{path}\""), TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.True(result.ExitCode == 0, result.StandardError);
        var video = new MediaStream { Index = 0, Codec = "mpeg4", Type = MediaStreamType.Video, Width = 64, Height = 64, RealFrameRate = 2, AverageFrameRate = 2, PixelFormat = "yuv420p", BitDepth = 8 };
        return (new MediaSourceInfo { Path = path, Protocol = MediaProtocol.File, Container = "mkv", MediaStreams = [video] }, video);
    }
}
