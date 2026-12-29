namespace Tesserafin.Controller.Setup;

/// <summary>
/// What the server can do with a folder.
/// </summary>
public enum LibraryFolderState
{
    /// <summary>
    /// The server reads the folder, and there is something in it.
    /// </summary>
    Readable,

    /// <summary>
    /// The folder is empty, as a disk that is not mounted.
    /// </summary>
    Empty,

    /// <summary>
    /// The folder does not exist.
    /// </summary>
    Missing,

    /// <summary>
    /// The server may not read the folder, or cannot.
    /// </summary>
    Unreadable
}
