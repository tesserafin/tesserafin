using System;
using System.Collections.Generic;

namespace Tesserafin.Model.Adoption;

/// <summary>
/// A Jellyfin import session. It never carries the Jellyfin API key.
/// </summary>
public sealed class AdoptionSessionDto
{
    /// <summary>
    /// Gets or sets the session id.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the state.
    /// </summary>
    public AdoptionSessionState State { get; set; }

    /// <summary>
    /// Gets or sets why the capture failed, when <see cref="State"/> is <see cref="AdoptionSessionState.Failed"/>.
    /// </summary>
    public AdoptionFailureReason? Failure { get; set; }

    /// <summary>
    /// Gets or sets when the session was created, in UTC.
    /// </summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin server address.
    /// </summary>
    public required string SourceUrl { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin server name, once captured.
    /// </summary>
    public string? SourceServerName { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin version, once known.
    /// </summary>
    public string? SourceVersion { get; set; }

    /// <summary>
    /// Gets or sets the number of movies, episodes and audio tracks captured.
    /// </summary>
    public int ItemCount { get; set; }

    /// <summary>
    /// Gets or sets the captured accounts.
    /// </summary>
    public IReadOnlyList<AdoptionSourceUserDto> SourceUsers { get; set; } = [];

    /// <summary>
    /// Gets or sets the captured libraries.
    /// </summary>
    public IReadOnlyList<AdoptionSourceLibraryDto> SourceLibraries { get; set; } = [];

    /// <summary>
    /// Gets or sets the mapping the server suggests, once captured.
    /// </summary>
    public AdoptionMappingDto? SuggestedMapping { get; set; }

    /// <summary>
    /// Gets or sets the mapping the administrator confirmed, once planned.
    /// </summary>
    public AdoptionMappingDto? Mapping { get; set; }

    /// <summary>
    /// Gets or sets the SHA-256 digest of the current plan, once planned.
    /// </summary>
    public string? PlanSha256 { get; set; }

    /// <summary>
    /// Gets or sets how many importable records the running or last apply or rollback has handled.
    /// </summary>
    public int Progress { get; set; }
}
