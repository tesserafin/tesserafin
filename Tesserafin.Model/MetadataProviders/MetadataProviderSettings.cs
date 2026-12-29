namespace Tesserafin.Model.MetadataProviders;

/// <summary>
/// The settings of the metadata providers that come with the server.
/// </summary>
public class MetadataProviderSettings
{
    /// <summary>
    /// Gets or sets the settings of TMDb.
    /// </summary>
    public TmdbSettings Tmdb { get; set; } = new();

    /// <summary>
    /// Gets or sets the settings of OMDb.
    /// </summary>
    public OmdbSettings Omdb { get; set; } = new();

    /// <summary>
    /// Gets or sets the settings of TheAudioDB.
    /// </summary>
    public AudioDbSettings AudioDb { get; set; } = new();

    /// <summary>
    /// Gets or sets the settings of MusicBrainz.
    /// </summary>
    public MusicBrainzSettings MusicBrainz { get; set; } = new();

    /// <summary>
    /// Gets or sets the settings of ListenBrainz.
    /// </summary>
    public ListenBrainzSettings ListenBrainz { get; set; } = new();

    /// <summary>
    /// Gets or sets the settings of the studio images.
    /// </summary>
    public StudioImagesSettings StudioImages { get; set; } = new();
}
