using System;

namespace Tesserafin.Data.Entities;

/// <summary>One explicit track choice shared across a viewer's episodes and devices.</summary>
public sealed class SeriesTrackPreference
{
    /// <summary>Gets the viewer.</summary>
    public required Guid UserId { get; init; }

    /// <summary>Gets the series.</summary>
    public required Guid SeriesId { get; init; }

    /// <summary>Gets a value indicating whether this is the subtitle choice.</summary>
    public required bool IsSubtitle { get; init; }

    /// <summary>Gets or sets the language. Null represents subtitles off.</summary>
    public string? Language { get; set; }

    /// <summary>Gets or sets a value indicating whether the track is forced.</summary>
    public bool IsForced { get; set; }

    /// <summary>Gets or sets a value indicating whether the track has hearing-impaired content.</summary>
    public bool IsHearingImpaired { get; set; }

    /// <summary>Gets or sets the title used to distinguish tracks of the same language and role.</summary>
    public string? Title { get; set; }
}
