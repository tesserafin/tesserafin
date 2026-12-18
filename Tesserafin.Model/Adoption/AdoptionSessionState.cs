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
    Failed = 3,

    /// <summary>
    /// The reviewed plan is being written.
    /// </summary>
    Applying = 4,

    /// <summary>
    /// The plan was written. The journal can undo it.
    /// </summary>
    Applied = 5,

    /// <summary>
    /// The server stopped while writing. Applying again resumes; rolling back undoes what was written.
    /// </summary>
    ApplyInterrupted = 6,

    /// <summary>
    /// The journal is being undone.
    /// </summary>
    RollingBack = 7,

    /// <summary>
    /// The journal was undone.
    /// </summary>
    RolledBack = 8,

    /// <summary>
    /// The server stopped while undoing. Rolling back again resumes.
    /// </summary>
    RollbackInterrupted = 9
}
