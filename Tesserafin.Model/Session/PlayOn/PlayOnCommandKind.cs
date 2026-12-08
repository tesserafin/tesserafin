namespace Tesserafin.Model.Session.PlayOn;

/// <summary>
/// A command a controller can send to a Play on receiver (RFC-0009 §4).
/// </summary>
public enum PlayOnCommandKind
{
    /// <summary>
    /// Start playing items. Admitted only while the receiver is idle.
    /// </summary>
    Play,

    /// <summary>
    /// Pause the active play session.
    /// </summary>
    Pause,

    /// <summary>
    /// Resume the active play session.
    /// </summary>
    Unpause,

    /// <summary>
    /// Seek the active play session.
    /// </summary>
    Seek,

    /// <summary>
    /// Stop the active play session.
    /// </summary>
    Stop,

    /// <summary>
    /// Set the receiver volume. The receiver must declare <see cref="GeneralCommandType.SetVolume"/>.
    /// </summary>
    SetVolume,

    /// <summary>
    /// Select an audio stream. The receiver must declare <see cref="GeneralCommandType.SetAudioStreamIndex"/>.
    /// </summary>
    SetAudioStreamIndex,

    /// <summary>
    /// Select a subtitle stream. The receiver must declare <see cref="GeneralCommandType.SetSubtitleStreamIndex"/>.
    /// </summary>
    SetSubtitleStreamIndex,
}
