using System.Collections.Generic;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Capture;

/// <summary>
/// Everything the importer read from the source server. Persisted with the session; never contains the API key.
/// </summary>
internal sealed class SourceCapture
{
    /// <summary>
    /// Gets or sets the source server id.
    /// </summary>
    public required string ServerId { get; set; }

    /// <summary>
    /// Gets or sets the source server name.
    /// </summary>
    public string? ServerName { get; set; }

    /// <summary>
    /// Gets or sets the source version.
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
