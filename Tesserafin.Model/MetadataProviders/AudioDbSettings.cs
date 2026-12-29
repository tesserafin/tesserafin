namespace Tesserafin.Model.MetadataProviders;

/// <summary>
/// The settings of TheAudioDB.
/// </summary>
public class AudioDbSettings
{
    /// <summary>
    /// Gets or sets the API key. Tesserafin has none of its own: without one, TheAudioDB is not used.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the name of an album is replaced by the one of TheAudioDB.
    /// </summary>
    public bool ReplaceAlbumName { get; set; }
}
