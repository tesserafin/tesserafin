using System.Collections.Generic;

namespace Tesserafin.Model.Adoption;

/// <summary>
/// The account and folder mapping of an import. A suggestion until the administrator confirms it.
/// </summary>
public sealed class AdoptionMappingDto
{
    /// <summary>
    /// Gets or sets one entry per Jellyfin account.
    /// </summary>
    public IReadOnlyList<AdoptionUserMappingDto> Users { get; set; } = [];

    /// <summary>
    /// Gets or sets the folder prefixes. A path that no prefix covers is compared unchanged.
    /// </summary>
    public IReadOnlyList<AdoptionPathMappingDto> Paths { get; set; } = [];
}
