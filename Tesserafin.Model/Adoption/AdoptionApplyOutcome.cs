namespace Tesserafin.Model.Adoption;

/// <summary>
/// What happened to an importable record when the plan was applied.
/// </summary>
public enum AdoptionApplyOutcome
{
    /// <summary>
    /// Written: the Tesserafin state was still empty.
    /// </summary>
    Imported = 0,

    /// <summary>
    /// Not written: the Tesserafin state changed after the plan was built.
    /// </summary>
    TargetChanged = 1,

    /// <summary>
    /// Not written: the Tesserafin item no longer exists.
    /// </summary>
    ItemMissing = 2,

    /// <summary>
    /// Not written: the Tesserafin account could not be used or created.
    /// </summary>
    AccountMissing = 3
}
