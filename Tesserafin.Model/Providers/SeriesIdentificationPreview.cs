using System;
using System.Collections.Generic;

namespace Tesserafin.Model.Providers;

/// <summary>A read-only sample of a proposed series identification.</summary>
/// <param name="CurrentName">The current series name.</param>
/// <param name="CurrentProviderIds">The current series identifiers.</param>
/// <param name="Revision">The series revision used to compute this preview.</param>
/// <param name="Episodes">A bounded sample of local episodes and proposed matches.</param>
public sealed record SeriesIdentificationPreview(
    string CurrentName,
    IReadOnlyDictionary<string, string> CurrentProviderIds,
    DateTime Revision,
    IReadOnlyList<SeriesIdentificationEpisode> Episodes);
