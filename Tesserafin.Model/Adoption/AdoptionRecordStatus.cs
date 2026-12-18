namespace Tesserafin.Model.Adoption;

/// <summary>
/// The planning outcome of one Jellyfin account and item. Only <see cref="Import"/> is ever written.
/// </summary>
public enum AdoptionRecordStatus
{
    /// <summary>
    /// The state will be imported into an empty target.
    /// </summary>
    Import = 0,

    /// <summary>
    /// The target already holds exactly this state.
    /// </summary>
    Unchanged = 1,

    /// <summary>
    /// The account is skipped by the mapping.
    /// </summary>
    UserSkipped = 2,

    /// <summary>
    /// The source state is malformed.
    /// </summary>
    SourceStateUnknown = 3,

    /// <summary>
    /// The source holds no state for this item.
    /// </summary>
    NoSourceState = 4,

    /// <summary>
    /// The item is not a movie, episode or audio track with a filesystem path.
    /// </summary>
    UnsupportedItem = 5,

    /// <summary>
    /// Two Jellyfin items map to the same target file. Neither history is imported.
    /// </summary>
    AmbiguousSourcePath = 6,

    /// <summary>
    /// Two Tesserafin items have the mapped path.
    /// </summary>
    AmbiguousPath = 7,

    /// <summary>
    /// No Tesserafin item has the mapped path.
    /// </summary>
    ItemUnmatched = 8,

    /// <summary>
    /// No item has the mapped path, but items share a provider identity. They need review.
    /// </summary>
    ProviderReview = 9,

    /// <summary>
    /// The path matches, but a provider identity disagrees.
    /// </summary>
    ProviderConflict = 10,

    /// <summary>
    /// A resume position exists, but the Tesserafin item has no known runtime.
    /// </summary>
    ResumeRuntimeUnknown = 11,

    /// <summary>
    /// A resume position exists, but the runtimes differ or the position is past the end.
    /// </summary>
    ResumeRuntimeConflict = 12,

    /// <summary>
    /// The target holds a different value. It is kept.
    /// </summary>
    TargetStateConflict = 13,

    /// <summary>
    /// The target already holds a value for this item. Nothing is merged.
    /// </summary>
    NonemptyTargetNotSupported = 14
}
