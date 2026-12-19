using System;
using System.Collections.Generic;
using Tesserafin.Data.Entities;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.Library;

/// <summary>Stores explicit track choices independently of playback progress.</summary>
public interface ISeriesTrackPreferences
{
    /// <summary>Saves a selected track, subtitles off (-1), or clears a choice (null).</summary>
    /// <param name="user">The viewer.</param>
    /// <param name="seriesId">The series containing the episode.</param>
    /// <param name="type">Audio or subtitle.</param>
    /// <param name="index">The selected stream index, -1 for off or null to clear.</param>
    /// <param name="streams">Streams available in this episode.</param>
    /// <returns>Whether the choice was accepted.</returns>
    bool Set(User user, Guid seriesId, MediaStreamType type, int? index, IReadOnlyList<MediaStream> streams);

    /// <summary>Resolves the viewer's saved choices against the current file.</summary>
    /// <param name="user">The viewer.</param>
    /// <param name="seriesId">The series containing the episode.</param>
    /// <param name="streams">Streams available in this episode.</param>
    /// <returns>The matching indices or null for each absent choice.</returns>
    (int? Audio, int? Subtitle) Resolve(User user, Guid seriesId, IReadOnlyList<MediaStream> streams);
}
