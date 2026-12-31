namespace Tesserafin.Model.Adoption;

/// <summary>
/// The kind of server that an import reads.
/// </summary>
public enum AdoptionSource
{
    /// <summary>
    /// A Jellyfin server.
    /// </summary>
    Jellyfin = 0,

    /// <summary>
    /// A Plex Media Server.
    /// </summary>
    Plex = 1
}
