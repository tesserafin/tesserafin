namespace Tesserafin.Model.Adoption;

/// <summary>
/// The report category of one plan record.
/// </summary>
public enum AdoptionRecordCategory
{
    /// <summary>
    /// The state will be imported.
    /// </summary>
    Import = 0,

    /// <summary>
    /// Nothing to import: the account is skipped, the source holds no usable state, or the target
    /// already holds the same state.
    /// </summary>
    Ignored = 1,

    /// <summary>
    /// The item matched, but importing would overwrite or contradict data. Nothing is written.
    /// </summary>
    Conflict = 2,

    /// <summary>
    /// No single Tesserafin item safely matches the Jellyfin item. Nothing is written.
    /// </summary>
    Unmatched = 3
}
