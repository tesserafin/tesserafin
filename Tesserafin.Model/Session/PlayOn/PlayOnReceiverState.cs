namespace Tesserafin.Model.Session.PlayOn;

/// <summary>
/// The playback state of a registered Play on receiver.
/// </summary>
public enum PlayOnReceiverState
{
    /// <summary>
    /// No active play session and no pending start.
    /// </summary>
    Idle,

    /// <summary>
    /// A start was admitted and is reserved until the receiver reports playback or the reservation expires.
    /// </summary>
    Starting,

    /// <summary>
    /// The receiver reports an active play session.
    /// </summary>
    Active,
}
