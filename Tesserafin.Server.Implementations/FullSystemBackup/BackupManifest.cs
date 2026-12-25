using System;

namespace Tesserafin.Server.Implementations.FullSystemBackup;

/// <summary>
/// Manifest type for backups internal structure.
/// </summary>
internal class BackupManifest
{
    public required Version ServerVersion { get; set; }

    public required Version BackupEngineVersion { get; set; }

    public required DateTimeOffset DateCreated { get; set; }

    /// <summary>
    /// Gets or sets the last migration of the database of the archive, if it has one.
    /// </summary>
    public string? LastMigration { get; set; }

    public required BackupOptions Options { get; set; }
}
