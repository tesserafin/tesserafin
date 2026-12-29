using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;

namespace Tesserafin.MediaEncoding.Encoder;

/// <summary>
/// Finds out what the chosen graphics card can do by asking it, before the first playback.
/// </summary>
public sealed class HardwareTrialRunner
{
    // A second one at the same time is safe: older NVIDIA drivers allow three encodings, not more.
    private const int Parallelism = 2;

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    private readonly IMediaEncoder _mediaEncoder;
    private readonly EncodingHelper _encodingHelper;
    private readonly IFfmpegProcessRunner _processRunner;
    private readonly IApplicationPaths _paths;
    private readonly ILogger<HardwareTrialRunner> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="HardwareTrialRunner"/> class.
    /// </summary>
    /// <param name="mediaEncoder">The encoder, which keeps the answers.</param>
    /// <param name="encodingHelper">The helper that builds the commands.</param>
    /// <param name="processRunner">What runs them.</param>
    /// <param name="paths">The paths of the server.</param>
    /// <param name="logger">The logger.</param>
    public HardwareTrialRunner(
        IMediaEncoder mediaEncoder,
        EncodingHelper encodingHelper,
        IFfmpegProcessRunner processRunner,
        IApplicationPaths paths,
        ILogger<HardwareTrialRunner> logger)
    {
        _mediaEncoder = mediaEncoder;
        _encodingHelper = encodingHelper;
        _processRunner = processRunner;
        _paths = paths;
        _logger = logger;
    }

    /// <summary>
    /// Runs the trials and gives the answers to the encoder.
    /// </summary>
    /// <param name="options">The options, with the chosen card.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A <see cref="Task"/>.</returns>
    public async Task RunAsync(EncodingOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        _mediaEncoder.HardwareVideo = default;
        if (options.HardwareAccelerationType == HardwareAccelerationType.none || !options.EnableHardwareEncoding)
        {
            return;
        }

        var directory = Path.Combine(_paths.TempDirectory, "hardware-trials-" + Guid.NewGuid().ToString("N"));
        try
        {
            await WriteSamplesAsync(directory, cancellationToken).ConfigureAwait(false);
            var proven = await RunAsync(HardwareTrials.Codecs(_encodingHelper, _mediaEncoder, options, directory), default, cancellationToken).ConfigureAwait(false);
            _mediaEncoder.HardwareVideo = await RunAsync(HardwareTrials.ToneMapping(_encodingHelper, _mediaEncoder, options, directory, proven), proven, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The graphics card could not be tried: only its H.264 encoder is used");
        }
        finally
        {
            DeleteSamples(directory);
        }
    }

    /// <summary>A sample that a scanner holds open does not undo the trials, nor stop the server from starting.</summary>
    private void DeleteSamples(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The samples in {Directory} could not be deleted", directory);
        }
    }

    private static async Task WriteSamplesAsync(string directory, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        foreach (var name in HardwareTrials.SampleNames)
        {
            var type = typeof(HardwareTrialRunner);
            var source = type.Assembly.GetManifestResourceStream(type.Namespace + ".Samples." + name)
                ?? throw new FileNotFoundException("A sample is missing from the program", name);
            await using (source.ConfigureAwait(false))
            {
                var target = File.Create(Path.Combine(directory, name));
                await using (target.ConfigureAwait(false))
                {
                    await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    private async Task<HardwareVideoSupport> RunAsync(IReadOnlyList<HardwareTrial> trials, HardwareVideoSupport proven, CancellationToken cancellationToken)
    {
        var succeeded = new ConcurrentBag<HardwareTrial>();
        await Parallel.ForEachAsync(
            trials,
            new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = cancellationToken },
            async (trial, token) =>
            {
                var result = await _processRunner.RunProbeAsync(trial.Command, _timeout, token).ConfigureAwait(false);
                if (!result.TimedOut && result.ExitCode == 0)
                {
                    succeeded.Add(trial);
                }
                else
                {
                    _logger.LogDebug("The graphics card does not do {Trial}: {Arguments} ended with {ExitCode}: {Error}", trial.Name, trial.Command.ArgumentLine, result.ExitCode, result.StandardError);
                }
            }).ConfigureAwait(false);

        _logger.LogInformation(
            "Graphics card trials: Succeeded={Succeeded} Failed={Failed}",
            succeeded.Select(trial => trial.Name).Order(StringComparer.Ordinal),
            trials.Except(succeeded).Select(trial => trial.Name).Order(StringComparer.Ordinal));
        return succeeded.Aggregate(proven, (sum, trial) => sum.With(trial.Proves));
    }
}
