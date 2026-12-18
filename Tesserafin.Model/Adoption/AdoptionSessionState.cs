namespace Tesserafin.Model.Adoption;

/// <summary>
/// Where a Jellyfin import session stands.
/// </summary>
public enum AdoptionSessionState
{
    /// <summary>
    /// The server is reading the Jellyfin server.
    /// </summary>
    Capturing = 0,

    /// <summary>
    /// The capture is stored and the session waits for a mapping.
    /// </summary>
    Captured = 1,

    /// <summary>
    /// A plan was built from the confirmed mapping and is ready for review.
    /// </summary>
    Planned = 2,

    /// <summary>
    /// The capture failed. <see cref="AdoptionSessionDto.Failure"/> says why.
    /// </summary>
    Failed = 3
}
