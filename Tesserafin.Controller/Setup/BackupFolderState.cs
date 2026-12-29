namespace Tesserafin.Controller.Setup;

/// <summary>
/// Whether a backup can be made.
/// </summary>
public enum BackupFolderState
{
    /// <summary>
    /// The server can write a backup.
    /// </summary>
    Ready,

    /// <summary>
    /// The disk has less free space than a backup needs.
    /// </summary>
    TooLittleSpace,

    /// <summary>
    /// The server cannot write in the folder.
    /// </summary>
    NotWritable
}
