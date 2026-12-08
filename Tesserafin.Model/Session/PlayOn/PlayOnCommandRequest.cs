namespace Tesserafin.Model.Session.PlayOn;

/// <summary>
/// A command together with the receiver state the controller last observed (RFC-0009 §5.4).
/// </summary>
public class PlayOnCommandRequest
{
    /// <summary>
    /// Gets or sets the receiver revision the controller last observed.
    /// </summary>
    public long ExpectedRevision { get; set; }

    /// <summary>
    /// Gets or sets the play session the command targets. Must be empty for <see cref="PlayOnCommandKind.Play"/>
    /// and must name the active play session for every other command.
    /// </summary>
    public string? ExpectedPlaySessionId { get; set; }

    /// <summary>
    /// Gets or sets the command.
    /// </summary>
    public PlayOnCommand Command { get; set; } = new();
}
