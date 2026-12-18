using System.ComponentModel.DataAnnotations;

namespace Tesserafin.Api.Models.AdoptionDtos;

/// <summary>
/// Starts a Jellyfin import.
/// </summary>
public class StartJellyfinAdoptionRequest
{
    /// <summary>
    /// Gets or sets the Jellyfin server address, such as <c>http://192.168.1.10:8096</c>.
    /// Plain HTTP is accepted only for local-network addresses.
    /// </summary>
    [Required]
    public required string ServerUrl { get; set; }

    /// <summary>
    /// Gets or sets a Jellyfin administrator API key. It is used for the capture only, then
    /// forgotten: it is never stored, logged or returned.
    /// </summary>
    [Required]
    public required string ApiKey { get; set; }
}
