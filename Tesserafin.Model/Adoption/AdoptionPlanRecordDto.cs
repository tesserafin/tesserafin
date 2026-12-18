using System;
using System.Collections.Generic;

namespace Tesserafin.Model.Adoption;

/// <summary>
/// One Jellyfin account and item, and what the plan does with it.
/// </summary>
public sealed class AdoptionPlanRecordDto
{
    /// <summary>
    /// Gets or sets the Jellyfin user id.
    /// </summary>
    public required string SourceUserId { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin item id.
    /// </summary>
    public required string SourceItemId { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin item name.
    /// </summary>
    public string? SourceItemName { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin item path after folder mapping.
    /// </summary>
    public string? MappedPath { get; set; }

    /// <summary>
    /// Gets or sets the matched Tesserafin item.
    /// </summary>
    public Guid? TargetItemId { get; set; }

    /// <summary>
    /// Gets or sets the status.
    /// </summary>
    public AdoptionRecordStatus Status { get; set; }

    /// <summary>
    /// Gets or sets the report category.
    /// </summary>
    public AdoptionRecordCategory Category { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin state.
    /// </summary>
    public AdoptionUserStateDto? SourceState { get; set; }

    /// <summary>
    /// Gets or sets the Tesserafin state when the plan was built, for a matched item.
    /// </summary>
    public AdoptionUserStateDto? TargetState { get; set; }

    /// <summary>
    /// Gets or sets the Tesserafin items sharing a provider identity, with <see cref="AdoptionRecordStatus.ProviderReview"/>.
    /// </summary>
    public IReadOnlyList<Guid>? CandidateItemIds { get; set; }

    /// <summary>
    /// Gets or sets what the apply did with this record; <c>null</c> before it reached it.
    /// </summary>
    public AdoptionApplyOutcome? ApplyOutcome { get; set; }

    /// <summary>
    /// Gets or sets what the rollback did with this record; <c>null</c> before it reached it.
    /// </summary>
    public AdoptionRollbackOutcome? RollbackOutcome { get; set; }
}
