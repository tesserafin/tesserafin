using System.ComponentModel.DataAnnotations;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Api.Models.AdoptionDtos;

/// <summary>
/// Starts an import.
/// </summary>
public class StartAdoptionRequest
{
    /// <summary>
    /// Gets or sets the kind of the source server.
    /// </summary>
    [Required]
    public required AdoptionSource Source { get; set; }

    /// <summary>
    /// Gets or sets the source server address, such as <c>http://192.168.1.10:8096</c>.
    /// Plain HTTP is accepted only for local-network addresses.
    /// </summary>
    [Required]
    public required string ServerUrl { get; set; }

    /// <summary>
    /// Gets or sets an administrator API key of Jellyfin, or the token of the owner of the Plex server. It is used for the capture only, then
    /// forgotten: it is never stored, logged or returned.
    /// </summary>
    [Required]
    public required string ApiKey { get; set; }
}
