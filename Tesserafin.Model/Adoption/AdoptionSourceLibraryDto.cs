using System.Collections.Generic;

namespace Tesserafin.Model.Adoption;

/// <summary>
/// A source library as captured.
/// </summary>
public sealed class AdoptionSourceLibraryDto
{
    /// <summary>
    /// Gets or sets the library name.
    /// </summary>
    public required string Name { get; set; }

    /// <summary>
    /// Gets or sets the collection type, when the source server reports one.
    /// </summary>
    public string? CollectionType { get; set; }

    /// <summary>
    /// Gets or sets the folders of the library, as the source server sees them.
    /// </summary>
    public IReadOnlyList<string> Locations { get; set; } = [];
}
