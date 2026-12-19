using System.Collections.Generic;

namespace Tesserafin.Model.Adoption;

/// <summary>
/// A Jellyfin library as captured.
/// </summary>
public sealed class AdoptionSourceLibraryDto
{
    /// <summary>
    /// Gets or sets the library name.
    /// </summary>
    public required string Name { get; set; }

    /// <summary>
    /// Gets or sets the collection type, when Jellyfin reports one.
    /// </summary>
    public string? CollectionType { get; set; }

    /// <summary>
    /// Gets or sets the folders of the library, as Jellyfin sees them.
    /// </summary>
    public IReadOnlyList<string> Locations { get; set; } = [];
}
