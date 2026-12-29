namespace Tesserafin.Model.MetadataProviders;

/// <summary>
/// The settings of MusicBrainz.
/// </summary>
public class MusicBrainzSettings
{
    /// <summary>
    /// The address of the official server.
    /// </summary>
    public const string DefaultServer = "https://musicbrainz.org";

    private string _server = DefaultServer;

    /// <summary>
    /// Gets or sets the address of the server.
    /// </summary>
    public string Server
    {
        get => _server;
        set => _server = string.IsNullOrWhiteSpace(value) ? DefaultServer : value.TrimEnd('/');
    }

    /// <summary>
    /// Gets or sets the seconds between two requests. The official server asks for at least one.
    /// </summary>
    public double RateLimit { get; set; } = 1.0;

    /// <summary>
    /// Gets or sets a value indicating whether the name of an artist is replaced by the one of MusicBrainz.
    /// </summary>
    public bool ReplaceArtistName { get; set; }
}
