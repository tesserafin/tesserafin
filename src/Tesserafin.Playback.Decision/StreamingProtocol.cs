namespace Tesserafin.Playback.Decision;

/// <summary>
/// The transport protocol an output stream is delivered over.
/// </summary>
public enum StreamingProtocol
{
    /// <summary>
    /// Plain HTTP progressive delivery.
    /// </summary>
    Http,

    /// <summary>
    /// HTTP Live Streaming delivery.
    /// </summary>
    Hls,
}
