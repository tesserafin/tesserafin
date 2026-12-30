namespace Tesserafin.Data.Enums;

/// <summary>
/// Defines how the boundaries of a segment are known.
/// </summary>
public enum MediaSegmentOrigin
{
    /// <summary>
    /// The file names the chapter.
    /// </summary>
    Chapter = 0,

    /// <summary>
    /// The server found the passage in several episodes. It can be wrong: a client may offer to skip it, but must
    /// not skip it by itself.
    /// </summary>
    Detected = 1,

    /// <summary>
    /// An administrator said so.
    /// </summary>
    Manual = 2
}
