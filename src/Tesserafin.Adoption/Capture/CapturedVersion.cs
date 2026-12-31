namespace Tesserafin.Adoption.Capture;

/// <summary>
/// Another file of the same film or episode.
/// </summary>
/// <param name="Path">The file path as the source server sees it.</param>
/// <param name="RunTimeTicks">The runtime.</param>
internal sealed record CapturedVersion(string Path, long? RunTimeTicks);
