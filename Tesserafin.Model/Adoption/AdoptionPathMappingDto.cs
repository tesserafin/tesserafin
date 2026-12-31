namespace Tesserafin.Model.Adoption;

/// <summary>
/// One folder prefix: the path on the source server on the left, the Tesserafin path to the same files on the right.
/// </summary>
public sealed class AdoptionPathMappingDto
{
    /// <summary>
    /// Gets or sets the folder prefix on the source server.
    /// </summary>
    public required string Source { get; set; }

    /// <summary>
    /// Gets or sets the Tesserafin folder prefix.
    /// </summary>
    public required string Target { get; set; }
}
