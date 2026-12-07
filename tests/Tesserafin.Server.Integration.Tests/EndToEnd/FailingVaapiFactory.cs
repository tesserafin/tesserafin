using System;
using System.IO;

namespace Tesserafin.Server.Integration.Tests.EndToEnd;

/// <summary>
/// The legacy-free Sessions host, started with VAAPI selected and an FFmpeg whose VAAPI
/// transcodes fail as a lost device does.
/// </summary>
/// <remarks>
/// No GPU is used, here or on a hosted runner: a script stands in front of the real FFmpeg. It
/// answers the startup vendor probe with <see cref="VaapiDriverLine"/>, passes the startup
/// encode probe, fails any HLS command naming VAAPI with the lines FFmpeg prints when the device
/// cannot be opened (exit 251), and hands everything else to the real FFmpeg. The VAAPI device is
/// an empty file, so the probe's existence check passes. Linux only: the server selects VAAPI
/// nowhere else.
/// </remarks>
public abstract class FailingVaapiFactory : DirectPlayFilmEndToEndTests.LegacyFreeFactory
{
    private readonly string _directory = Directory.CreateTempSubdirectory("tesserafin-hw-standin-").FullName;

    /// <summary>
    /// Gets the file each failed VAAPI command is appended to.
    /// </summary>
    public string FailedCommandsFile => Path.Combine(_directory, "failed-commands");

    /// <summary>
    /// Gets the configured VAAPI device (an empty file).
    /// </summary>
    public string Device => Path.Combine(_directory, "renderD128");

    /// <summary>
    /// Gets the line the stand-in prints for the startup vendor probe, as FFmpeg's verbose
    /// device initialisation does: it names the driver the server classifies the device by.
    /// </summary>
    protected abstract string VaapiDriverLine { get; }

    /// <inheritdoc/>
    protected override string EncodingOptionsXml => FormattableString.Invariant(
        $"""
        <?xml version="1.0" encoding="utf-8"?>
        <EncodingOptions>
          <EnableHardwareEncoding>true</EnableHardwareEncoding>
          <HardwareAccelerationType>vaapi</HardwareAccelerationType>
          <VaapiDevice>{Device}</VaapiDevice>
        </EncodingOptions>
        """);

    /// <inheritdoc/>
    protected override string ServerFfmpegPath
    {
        get
        {
            var real = base.ServerFfmpegPath;
            if (OperatingSystem.IsWindows())
            {
                return real;
            }

            File.WriteAllText(Device, string.Empty);
            File.WriteAllText(FailedCommandsFile, string.Empty);
            var ffmpeg = Path.Combine(_directory, "ffmpeg");
            File.WriteAllText(ffmpeg, FormattableString.Invariant(
                $$"""
                #!/bin/sh
                args="$*"
                case "$args" in
                  "-v verbose -hide_banner -init_hw_device vaapi=va:"*)
                    echo "[AVHWDeviceContext @ 0x55d0c0a1b2c0] {{VaapiDriverLine}}" >&2
                    exit 0 ;;
                  *"-init_hw_device vaapi"*"-f null -"*) exit 0 ;;
                  *vaapi*"-f hls"*)
                    printf '%s\n' "$args" >> '{{FailedCommandsFile}}'
                    echo "[AVHWDeviceContext @ 0x55d0c0a1b2c0] Failed to initialise VAAPI connection: -1 (unknown libva error)." >&2
                    echo "Device creation failed: -5." >&2
                    exit 251 ;;
                esac
                exec '{{real}}' "$@"

                """));
            File.WriteAllText(Path.Combine(_directory, "ffprobe"), FormattableString.Invariant($"#!/bin/sh\nexec '{EndToEndMediaFixtures.FfprobePath}' \"$@\"\n"));
            foreach (var script in new[] { "ffmpeg", "ffprobe" })
            {
                File.SetUnixFileMode(Path.Combine(_directory, script), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            return ffmpeg;
        }
    }
}
