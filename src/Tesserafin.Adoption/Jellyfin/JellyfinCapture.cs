using System.Collections.Generic;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Jellyfin;

/// <summary>
/// Everything the importer read from Jellyfin. Persisted with the session; never contains the API key.
/// </summary>
internal sealed class JellyfinCapture
{
    /// <summary>
    /// Gets or sets the Jellyfin server id.
    /// </summary>
    public required string ServerId { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin server name.
    /// </summary>
    public string? ServerName { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin version.
    /// </summary>
    public required string Version { get; set; }

    /// <summary>
    /// Gets or sets the accounts.
    /// </summary>
    public List<CapturedUser> Users { get; set; } = [];

    /// <summary>
    /// Gets or sets the libraries.
    /// </summary>
    public List<AdoptionSourceLibraryDto> Libraries { get; set; } = [];

    /// <summary>
    /// Gets or sets every movie, episode and audio track.
    /// </summary>
    public List<CapturedItem> Items { get; set; } = [];

    /// <summary>
    /// Gets or sets, per account id, the items for which the account holds state.
    /// </summary>
    public Dictionary<string, List<CapturedState>> States { get; set; } = [];
}
