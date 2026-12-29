namespace Tesserafin.Controller.Updates;

/// <summary>
/// What is known of the published versions.
/// </summary>
public enum UpdateState
{
    /// <summary>
    /// No newer version is published.
    /// </summary>
    Current,

    /// <summary>
    /// A newer version is published.
    /// </summary>
    Available,

    /// <summary>
    /// The published versions could not be read.
    /// </summary>
    Unreachable,

    /// <summary>
    /// The administrator turned the check off.
    /// </summary>
    Off
}
