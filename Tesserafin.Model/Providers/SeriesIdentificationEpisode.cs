using System;

namespace Tesserafin.Model.Providers;

/// <summary>The proposed match for one local episode.</summary>
/// <param name="Id">The local episode identifier.</param>
/// <param name="Name">The current local episode name.</param>
/// <param name="Season">The season number, if available.</param>
/// <param name="Episode">The episode number, if available.</param>
/// <param name="ProposedName">The catalogue name when one episode matches.</param>
/// <param name="Status">The mapping confidence of this sample.</param>
public sealed record SeriesIdentificationEpisode(
    Guid Id,
    string Name,
    int? Season,
    int? Episode,
    string? ProposedName,
    SeriesIdentificationEpisodeStatus Status);
