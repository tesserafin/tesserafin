using System.Collections.Generic;

namespace Tesserafin.Model.Adoption;

/// <summary>
/// Applies the plan the administrator reviewed.
/// </summary>
public sealed class AdoptionApplyDto
{
    /// <summary>
    /// Gets or sets the digest of the reviewed plan. The apply is refused if the plan changed since.
    /// </summary>
    public required string PlanSha256 { get; set; }

    /// <summary>
    /// Gets or sets one entry per account the plan creates and that does not exist yet.
    /// </summary>
    public IReadOnlyList<AdoptionNewAccountDto> NewAccounts { get; set; } = [];
}
