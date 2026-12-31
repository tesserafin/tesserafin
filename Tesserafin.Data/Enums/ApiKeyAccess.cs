namespace Tesserafin.Data.Enums;

/// <summary>
/// What an application may do with its key.
/// </summary>
public enum ApiKeyAccess
{
    /// <summary>
    /// All that an administrator can do.
    /// </summary>
    Everything = 0,

    /// <summary>
    /// Say which files of the libraries were added, changed or deleted, and nothing else.
    /// </summary>
    LibraryChanges = 1
}
