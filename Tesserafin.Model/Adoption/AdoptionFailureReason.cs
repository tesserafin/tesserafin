namespace Tesserafin.Model.Adoption;

/// <summary>
/// Why a capture failed. Each value is a fixed reason; no failure carries source data.
/// </summary>
public enum AdoptionFailureReason
{
    /// <summary>
    /// The source server could not be reached, or did not answer in time.
    /// </summary>
    Unreachable = 0,

    /// <summary>
    /// The API key was refused, or it is not an administrator key.
    /// </summary>
    Unauthorized = 1,

    /// <summary>
    /// The server is not the kind that was announced, such as a Plex address given for a Jellyfin import.
    /// </summary>
    WrongServer = 2,

    /// <summary>
    /// The version of the source server is not supported.
    /// </summary>
    UnsupportedVersion = 3,

    /// <summary>
    /// The source library or server changed during the capture. Retry while it is idle.
    /// </summary>
    SourceChanged = 4,

    /// <summary>
    /// The library exceeds the import limits.
    /// </summary>
    LimitExceeded = 5,

    /// <summary>
    /// The source server returned a response the importer does not accept.
    /// </summary>
    InvalidResponse = 6,

    /// <summary>
    /// The source server answered with a redirect. Redirects are refused so the API key never moves.
    /// </summary>
    Redirected = 7,

    /// <summary>
    /// The Tesserafin server stopped during the capture.
    /// </summary>
    Interrupted = 8
}
