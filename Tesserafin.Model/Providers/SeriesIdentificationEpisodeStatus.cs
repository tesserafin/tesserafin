namespace Tesserafin.Model.Providers;

/// <summary>Outcome of matching a local episode to a proposed series identity.</summary>
public enum SeriesIdentificationEpisodeStatus
{
    /// <summary>A single catalogue episode matches the local season and episode number.</summary>
    Matched,

    /// <summary>The local numbering or catalogue results admit multiple interpretations.</summary>
    Ambiguous,

    /// <summary>The provider returned no uniquely matching numbered episode.</summary>
    Unresolved
}
