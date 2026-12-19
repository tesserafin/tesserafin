using System.Collections.Generic;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption;

/// <summary>
/// The small part of a capture the wizard reads often, stored apart from the full capture.
/// </summary>
internal sealed class AdoptionSessionSummary
{
    /// <summary>
    /// Gets or sets the captured accounts.
    /// </summary>
    public List<AdoptionSourceUserDto> Users { get; set; } = [];

    /// <summary>
    /// Gets or sets the captured libraries.
    /// </summary>
    public List<AdoptionSourceLibraryDto> Libraries { get; set; } = [];

    /// <summary>
    /// Gets or sets the suggested mapping.
    /// </summary>
    public AdoptionMappingDto? SuggestedMapping { get; set; }
}
