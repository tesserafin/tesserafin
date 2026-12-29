namespace Tesserafin.Model.MetadataProviders;

/// <summary>
/// The settings of ListenBrainz.
/// </summary>
public class ListenBrainzSettings
{
    /// <summary>
    /// The address of the official Labs server.
    /// </summary>
    public const string DefaultLabsServer = "https://labs.api.listenbrainz.org";

    private string _labsServer = DefaultLabsServer;

    /// <summary>
    /// Gets or sets the address of the Labs server.
    /// </summary>
    public string LabsServer
    {
        get => _labsServer;
        set => _labsServer = string.IsNullOrWhiteSpace(value) ? DefaultLabsServer : value.TrimEnd('/');
    }

    /// <summary>
    /// Gets or sets how similar artists are found.
    /// </summary>
    public SimilarityAlgorithm Algorithm { get; set; } = SimilarityAlgorithm.SessionBased1825Days;

    /// <summary>
    /// Gets or sets the seconds between two requests. The official server asks for at least one.
    /// </summary>
    public double RateLimit { get; set; } = 1.0;

    /// <summary>
    /// Gets or sets the cache duration in days for similar artists. A value of 0 disables caching.
    /// </summary>
    public int SimilarItemsCacheDays { get; set; } = 14;
}
