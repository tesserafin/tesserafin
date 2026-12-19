using System;

namespace Tesserafin.Adoption.Jellyfin;

/// <summary>
/// The Jellyfin versions the importer accepts: 10.11.x and 12.x (RFC-0010 §9).
/// </summary>
internal static class JellyfinSourceVersion
{
    /// <summary>
    /// The product name Jellyfin reports in its public system information.
    /// </summary>
    public const string ProductName = "Jellyfin Server";

    /// <summary>
    /// Returns whether a reported version is supported.
    /// </summary>
    /// <param name="version">The version Jellyfin reports.</param>
    /// <returns><c>true</c> for 10.11.x and 12.x.</returns>
    public static bool IsSupported(string? version)
    {
        if (!Version.TryParse(version, out var parsed))
        {
            return false;
        }

        return (parsed.Major == 10 && parsed.Minor == 11) || parsed.Major == 12;
    }
}
