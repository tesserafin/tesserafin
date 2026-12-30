using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Model.Entities;

namespace Tesserafin.MediaEncoding.Encoder;

/// <summary>
/// Tries the graphics card when the server starts, and again when its settings change: the switch
/// of the dashboard acts at once.
/// </summary>
public sealed class HardwareSetup : IDisposable
{
    private readonly IServerConfigurationManager _configurationManager;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly HardwareTrialRunner _trials;
    private readonly ILogger<HardwareSetup> _logger;
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "Cancelled trials release it after Dispose, and its wait handle is never used.")]
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stopping = new();
    private (bool Enabled, HardwareAccelerationType Type, string? VaapiDevice, string? QsvDevice) _tried;

    /// <summary>
    /// Initializes a new instance of the <see cref="HardwareSetup"/> class.
    /// </summary>
    /// <param name="configurationManager">The configuration of the server.</param>
    /// <param name="mediaEncoder">The encoder, which chooses the card.</param>
    /// <param name="trials">What finds out what the card can do.</param>
    /// <param name="logger">The logger.</param>
    public HardwareSetup(
        IServerConfigurationManager configurationManager,
        IMediaEncoder mediaEncoder,
        HardwareTrialRunner trials,
        ILogger<HardwareSetup> logger)
    {
        _configurationManager = configurationManager;
        _mediaEncoder = mediaEncoder;
        _trials = trials;
        _logger = logger;
    }

    /// <summary>
    /// Tries the card that <see cref="IMediaEncoder.SetFFmpegPath"/> has just chosen, then follows the settings.
    /// </summary>
    /// <returns>A <see cref="Task"/>.</returns>
    public async Task StartAsync()
    {
        // Settings saved during the trials wait for their end, then are compared with those that were tried.
        await _gate.WaitAsync(_stopping.Token).ConfigureAwait(false);
        try
        {
            _tried = Settings();
            _configurationManager.NamedConfigurationUpdated += OnConfigurationUpdated;
            await _trials.RunAsync(_configurationManager.GetEncodingOptions(), _stopping.Token).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _configurationManager.NamedConfigurationUpdated -= OnConfigurationUpdated;
        _stopping.Cancel();
        _stopping.Dispose();
    }

    /// <summary>
    /// Chooses and tries the card again if its settings are not those of the last time.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A <see cref="Task"/>.</returns>
    internal async Task ApplyAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Settings() == _tried)
            {
                return;
            }

            // The choice is saved into the settings, which calls this method again: it is over by then.
            _mediaEncoder.SelectHardware();
            _tried = Settings();
            await _trials.RunAsync(_configurationManager.GetEncodingOptions(), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private (bool Enabled, HardwareAccelerationType Type, string? VaapiDevice, string? QsvDevice) Settings()
    {
        var options = _configurationManager.GetEncodingOptions();
        return (options.EnableHardwareEncoding, options.HardwareAccelerationType, options.VaapiDevice, options.QsvDevice);
    }

    private void OnConfigurationUpdated(object? sender, ConfigurationUpdateEventArgs e)
    {
        if (!string.Equals(e.Key, "encoding", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Several seconds of work: the page that saved the settings does not wait for it.
        var token = _stopping.Token;
        _ = Task.Run(
            async () =>
            {
                try
                {
                    await ApplyAsync(token).ConfigureAwait(false);
                }
                catch (Exception ex) when (token.IsCancellationRequested)
                {
                    _logger.LogDebug(ex, "The server stops before the graphics card was tried");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "The graphics card could not be tried with its new settings");
                }
            },
            token);
    }
}
