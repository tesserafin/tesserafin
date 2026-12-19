using System;

namespace Tesserafin.Data.Entities;

/// <summary>
/// One importable record of an applied Jellyfin import, with what it wrote and what was there
/// before, so the import can be undone even after a restart. Holds no secret.
/// </summary>
public class AdoptionJournalRecord
{
    /// <summary>
    /// Gets or sets the id.
    /// </summary>
    public long Id { get; set; }

    /// <summary>
    /// Gets or sets the import session.
    /// </summary>
    public Guid SessionId { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin account id.
    /// </summary>
    public required string SourceUserId { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin item id.
    /// </summary>
    public required string SourceItemId { get; set; }

    /// <summary>
    /// Gets or sets the Tesserafin account written to.
    /// </summary>
    public Guid? UserId { get; set; }

    /// <summary>
    /// Gets or sets the Tesserafin item written to.
    /// </summary>
    public Guid ItemId { get; set; }

    /// <summary>
    /// Gets or sets the user data keys written, as JSON, each with whether its row existed before.
    /// </summary>
    public string? Keys { get; set; }

    /// <summary>
    /// Gets or sets the five imported fields before the write, as JSON.
    /// </summary>
    public string? Before { get; set; }

    /// <summary>
    /// Gets or sets the five imported fields as written, as JSON.
    /// </summary>
    public string? After { get; set; }

    /// <summary>
    /// Gets or sets the <c>AdoptionApplyOutcome</c>.
    /// </summary>
    public int Outcome { get; set; }

    /// <summary>
    /// Gets or sets when the record was handled.
    /// </summary>
    public DateTime AppliedAt { get; set; }

    /// <summary>
    /// Gets or sets the <c>AdoptionRollbackOutcome</c>, once rolled back.
    /// </summary>
    public int? RollbackOutcome { get; set; }

    /// <summary>
    /// Gets or sets when the record was rolled back.
    /// </summary>
    public DateTime? RolledBackAt { get; set; }
}
