namespace Tesserafin.Model.MetadataProviders;

/// <summary>
/// The settings of OMDb.
/// </summary>
public class OmdbSettings
{
    /// <summary>
    /// Gets or sets the API key. Tesserafin has none of its own: without one, OMDb is not used.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the cast and the crew are fetched.
    /// </summary>
    public bool CastAndCrew { get; set; }
}
