using System.ComponentModel.DataAnnotations;

namespace Tesserafin.Api.Models.MediaSegmentDtos;

/// <summary>
/// Where a part of an episode is.
/// </summary>
public class SegmentTimesDto
{
    /// <summary>
    /// Gets or sets where it starts.
    /// </summary>
    [Required]
    public long StartTicks { get; set; }

    /// <summary>
    /// Gets or sets where it ends.
    /// </summary>
    [Required]
    public long EndTicks { get; set; }
}
