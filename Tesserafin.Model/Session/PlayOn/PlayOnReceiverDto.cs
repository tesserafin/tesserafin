namespace Tesserafin.Model.Session.PlayOn;

/// <summary>
/// The current state of a registered Play on receiver.
/// </summary>
public class PlayOnReceiverDto
{
    /// <summary>
    /// Gets or sets the opaque receiver reference. A new registration of the same receiver replaces it.
    /// </summary>
    public string Reference { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the revision. It only increases for one reference.
    /// </summary>
    public long Revision { get; set; }

    /// <summary>
    /// Gets or sets the playback state.
    /// </summary>
    public PlayOnReceiverState State { get; set; }

    /// <summary>
    /// Gets or sets the active play session, when <see cref="State"/> is <see cref="PlayOnReceiverState.Active"/>.
    /// </summary>
    public string? PlaySessionId { get; set; }

    /// <summary>
    /// Gets or sets the device name. Display only; it is not an identity.
    /// </summary>
    public string? DeviceName { get; set; }

    /// <summary>
    /// Gets or sets the client name. Display only.
    /// </summary>
    public string? Client { get; set; }
}
