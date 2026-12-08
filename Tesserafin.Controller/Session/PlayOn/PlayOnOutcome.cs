namespace Tesserafin.Controller.Session.PlayOn;

/// <summary>
/// The outcome of a Play on request.
/// </summary>
public enum PlayOnOutcome
{
    /// <summary>
    /// The request was accepted.
    /// </summary>
    Admitted,

    /// <summary>
    /// The reference, the revision or the targeted play session no longer matches the receiver.
    /// </summary>
    Stale,

    /// <summary>
    /// The caller may not control this receiver. Nothing changed.
    /// </summary>
    Refused,

    /// <summary>
    /// The receiver does not declare the command.
    /// </summary>
    Unsupported,

    /// <summary>
    /// The command is missing a required argument.
    /// </summary>
    Invalid,

    /// <summary>
    /// The reference is unknown or was superseded.
    /// </summary>
    Unknown,
}
