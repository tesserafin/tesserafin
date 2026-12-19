using System;

namespace Tesserafin.Model.Adoption;

/// <summary>
/// One Jellyfin account in the final report.
/// </summary>
public sealed class AdoptionReportAccountDto
{
    /// <summary>
    /// Gets or sets the Jellyfin account id.
    /// </summary>
    public required string SourceUserId { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin account name.
    /// </summary>
    public required string SourceName { get; set; }

    /// <summary>
    /// Gets or sets the action the mapping chose.
    /// </summary>
    public AdoptionUserAction Action { get; set; }

    /// <summary>
    /// Gets or sets the Tesserafin account, once known.
    /// </summary>
    public Guid? TargetUserId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this import created the Tesserafin account.
    /// </summary>
    public bool AccountCreated { get; set; }

    /// <summary>
    /// Gets or sets what the rollback did with a created account.
    /// </summary>
    public AdoptionRollbackOutcome? AccountRollback { get; set; }

    /// <summary>
    /// Gets or sets the records written.
    /// </summary>
    public int Imported { get; set; }

    /// <summary>
    /// Gets or sets the records ignored.
    /// </summary>
    public int Ignored { get; set; }

    /// <summary>
    /// Gets or sets the records in conflict, at plan time or when applied.
    /// </summary>
    public int Conflict { get; set; }

    /// <summary>
    /// Gets or sets the records with no Tesserafin item.
    /// </summary>
    public int Unmatched { get; set; }

    /// <summary>
    /// Gets or sets the imported records the rollback restored.
    /// </summary>
    public int RolledBack { get; set; }

    /// <summary>
    /// Gets or sets the imported records the rollback left because they changed after the import.
    /// </summary>
    public int ChangedSinceImport { get; set; }
}
