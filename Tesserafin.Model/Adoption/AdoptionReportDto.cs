using System;
using System.Collections.Generic;

namespace Tesserafin.Model.Adoption;

/// <summary>
/// The final report of an import: what was imported, ignored, in conflict and not matched, and
/// what a rollback restored.
/// </summary>
public sealed class AdoptionReportDto
{
    /// <summary>
    /// Gets or sets the session id.
    /// </summary>
    public Guid SessionId { get; set; }

    /// <summary>
    /// Gets or sets the session state.
    /// </summary>
    public AdoptionSessionState State { get; set; }

    /// <summary>
    /// Gets or sets the digest of the applied plan.
    /// </summary>
    public required string PlanSha256 { get; set; }

    /// <summary>
    /// Gets or sets when the apply finished.
    /// </summary>
    public DateTime? AppliedAt { get; set; }

    /// <summary>
    /// Gets or sets when the rollback finished.
    /// </summary>
    public DateTime? RolledBackAt { get; set; }

    /// <summary>
    /// Gets or sets one entry per Jellyfin account.
    /// </summary>
    public IReadOnlyList<AdoptionReportAccountDto> Accounts { get; set; } = [];
}
