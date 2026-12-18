namespace Tesserafin.Model.Adoption;

/// <summary>
/// What happened to an imported record or a created account when the import was rolled back.
/// </summary>
public enum AdoptionRollbackOutcome
{
    /// <summary>
    /// Restored to what it was before the import, or the created account was deleted.
    /// </summary>
    Restored = 0,

    /// <summary>
    /// Left as it is: it changed after the import (the viewer watched, or the account was used).
    /// </summary>
    ChangedSinceImport = 1
}
