namespace Tesserafin.Model.Adoption;

/// <summary>
/// A source account as captured.
/// </summary>
public sealed class AdoptionSourceUserDto
{
    /// <summary>
    /// Gets or sets the source user id.
    /// </summary>
    public required string Id { get; set; }

    /// <summary>
    /// Gets or sets the source user name.
    /// </summary>
    public required string Name { get; set; }

    /// <summary>
    /// Gets or sets the number of items for which this account holds state.
    /// </summary>
    public int StateCount { get; set; }
}
