namespace Tesserafin.Model.Adoption;

/// <summary>
/// Why a Jellyfin capture failed. Each value is a fixed reason; no failure carries source data.
/// </summary>
public enum AdoptionFailureReason
{
    /// <summary>
    /// The Jellyfin server could not be reached, or did not answer in time.
    /// </summary>
    Unreachable = 0,

    /// <summary>
    /// The API key was refused, or it is not an administrator key.
    /// </summary>
    Unauthorized = 1,

    /// <summary>
    /// The server does not identify itself as Jellyfin.
    /// </summary>
    NotJellyfin = 2,

    /// <summary>
    /// The Jellyfin version is outside 10.11.x and 12.x.
    /// </summary>
    UnsupportedVersion = 3,

    /// <summary>
    /// The Jellyfin library or server changed during the capture. Retry while Jellyfin is idle.
    /// </summary>
    SourceChanged = 4,

    /// <summary>
    /// The library exceeds the import limits.
    /// </summary>
    LimitExceeded = 5,

    /// <summary>
    /// Jellyfin returned a response the importer does not accept.
    /// </summary>
    InvalidResponse = 6,

    /// <summary>
    /// Jellyfin answered with a redirect. Redirects are refused so the API key never moves.
    /// </summary>
    Redirected = 7,

    /// <summary>
    /// The Tesserafin server stopped during the capture.
    /// </summary>
    Interrupted = 8
}
