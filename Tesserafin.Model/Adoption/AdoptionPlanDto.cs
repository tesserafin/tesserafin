using System;
using System.Collections.Generic;

namespace Tesserafin.Model.Adoption;

/// <summary>
/// The summary of a plan, for review. Records are paged separately.
/// </summary>
public sealed class AdoptionPlanDto
{
    /// <summary>
    /// Gets or sets the session id.
    /// </summary>
    public Guid SessionId { get; set; }

    /// <summary>
    /// Gets or sets the SHA-256 digest that apply must present.
    /// </summary>
    public required string Sha256 { get; set; }

    /// <summary>
    /// Gets or sets when the plan was built, in UTC.
    /// </summary>
    public DateTime BuiltAt { get; set; }

    /// <summary>
    /// Gets or sets the per-account summary.
    /// </summary>
    public IReadOnlyList<AdoptionPlanAccountDto> Accounts { get; set; } = [];

    /// <summary>
    /// Gets or sets the record count of each status present in the plan.
    /// </summary>
    public IReadOnlyDictionary<AdoptionRecordStatus, int> StatusCounts { get; set; } = new Dictionary<AdoptionRecordStatus, int>();
}
