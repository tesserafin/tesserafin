namespace Tesserafin.Controller.Setup;

/// <summary>
/// Where the backups go.
/// </summary>
/// <param name="Path">The path of the folder.</param>
/// <param name="State">Whether a backup can be made.</param>
public sealed record BackupReport(string Path, BackupFolderState State);
