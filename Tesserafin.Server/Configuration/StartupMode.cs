namespace Tesserafin.Server.Configuration;

/// <summary>
/// Defines types for usage with the <see cref="StartupOptions.StartupMode"/>.
/// </summary>
public enum StartupMode
{
    /// <summary>
    /// Default startup mode, runs the reefin server in normal operation.
    /// </summary>
    MediaServer = 0,

    /// <summary>
    /// Creates or upgrades the database, then shuts down.
    /// </summary>
    MigrateSystem = 1
}
