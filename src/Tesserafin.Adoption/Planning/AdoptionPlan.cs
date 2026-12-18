using System.Collections.Generic;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Planning;

/// <summary>
/// A built plan: every record, and the per-account summary.
/// </summary>
internal sealed class AdoptionPlan
{
    /// <summary>
    /// Gets or sets the records, ordered by Jellyfin account id then item id.
    /// </summary>
    public List<AdoptionPlanRecordDto> Records { get; set; } = [];

    /// <summary>
    /// Gets or sets the per-account summary, ordered by Jellyfin account id.
    /// </summary>
    public List<AdoptionPlanAccountDto> Accounts { get; set; } = [];
}
