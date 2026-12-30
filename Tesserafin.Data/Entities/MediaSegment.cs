using System;
using System.ComponentModel.DataAnnotations.Schema;
using Tesserafin.Data.Enums;

namespace Tesserafin.Data.Entities;

/// <summary>
/// A part of a media: its intro, its credits and so on.
/// </summary>
public class MediaSegment
{
    /// <summary>
    /// Gets or sets the id of the media segment.
    /// </summary>
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the id of the associated item.
    /// </summary>
    public Guid ItemId { get; set; }

    /// <summary>
    /// Gets or sets the Type of content this segment defines.
    /// </summary>
    public MediaSegmentType Type { get; set; }

    /// <summary>
    /// Gets or sets the end of the segment.
    /// </summary>
    public long EndTicks { get; set; }

    /// <summary>
    /// Gets or sets the start of the segment.
    /// </summary>
    public long StartTicks { get; set; }

    /// <summary>
    /// Gets or sets how the boundaries are known.
    /// </summary>
    public MediaSegmentOrigin Origin { get; set; }
}
