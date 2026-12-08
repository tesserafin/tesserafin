using System;
using System.Collections.Generic;

namespace Tesserafin.Model.Session.PlayOn;

/// <summary>
/// A command for a Play on receiver.
/// </summary>
public class PlayOnCommand
{
    /// <summary>
    /// Gets or sets the command.
    /// </summary>
    public PlayOnCommandKind Kind { get; set; }

    /// <summary>
    /// Gets or sets the items to play. Required for <see cref="PlayOnCommandKind.Play"/>.
    /// </summary>
    public IReadOnlyList<Guid>? ItemIds { get; set; }

    /// <summary>
    /// Gets or sets the start position for <see cref="PlayOnCommandKind.Play"/>.
    /// </summary>
    public long? StartPositionTicks { get; set; }

    /// <summary>
    /// Gets or sets the target position. Required for <see cref="PlayOnCommandKind.Seek"/>.
    /// </summary>
    public long? SeekPositionTicks { get; set; }

    /// <summary>
    /// Gets or sets the volume, 0 to 100. Required for <see cref="PlayOnCommandKind.SetVolume"/>.
    /// </summary>
    public int? Volume { get; set; }

    /// <summary>
    /// Gets or sets the stream index. Required for the stream selection commands.
    /// </summary>
    public int? StreamIndex { get; set; }
}
