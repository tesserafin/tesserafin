using System;
using System.Collections.Generic;
using Tesserafin.Model.Entities;

namespace Tesserafin.Model.Lyrics;

/// <summary>
/// Lyric search request.
/// </summary>
public class LyricSearchRequest : IHasProviderIds
{
    /// <summary>
    /// Gets or sets the media path.
    /// </summary>
    public string? MediaPath { get; set; }

    /// <summary>
    /// Gets or sets the album artist names.
    /// </summary>
    public IReadOnlyList<string>? AlbumArtistsNames { get; set; }

    /// <summary>
    /// Gets or sets the artist names.
    /// </summary>
    public IReadOnlyList<string>? ArtistNames { get; set; }

    /// <summary>
    /// Gets or sets the album name.
    /// </summary>
    public string? AlbumName { get; set; }

    /// <summary>
    /// Gets or sets the song name.
    /// </summary>
    public string? SongName { get; set; }

    /// <summary>
    /// Gets or sets the track duration in ticks.
    /// </summary>
    public long? Duration { get; set; }

    /// <inheritdoc />
    public Dictionary<string, string> ProviderIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets or sets a value indicating whether to search all providers.
    /// </summary>
    public bool SearchAllProviders { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether this request is automated.
    /// </summary>
    public bool IsAutomated { get; set; }
}
