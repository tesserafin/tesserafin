using System;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Planning;

/// <summary>
/// The report category of each status (RFC-0010 §3.6).
/// </summary>
internal static class AdoptionStatusCategories
{
    /// <summary>
    /// Gets the category of a status.
    /// </summary>
    /// <param name="status">The status.</param>
    /// <returns>The category.</returns>
    public static AdoptionRecordCategory Of(AdoptionRecordStatus status) => status switch
    {
        AdoptionRecordStatus.Import => AdoptionRecordCategory.Import,
        AdoptionRecordStatus.Unchanged
            or AdoptionRecordStatus.UserSkipped
            or AdoptionRecordStatus.SourceStateUnknown
            or AdoptionRecordStatus.NoSourceState
            or AdoptionRecordStatus.UnsupportedItem => AdoptionRecordCategory.Ignored,
        AdoptionRecordStatus.ProviderConflict
            or AdoptionRecordStatus.ResumeRuntimeUnknown
            or AdoptionRecordStatus.ResumeRuntimeConflict
            or AdoptionRecordStatus.TargetStateConflict
            or AdoptionRecordStatus.NonemptyTargetNotSupported => AdoptionRecordCategory.Conflict,
        AdoptionRecordStatus.AmbiguousSourcePath
            or AdoptionRecordStatus.AmbiguousPath
            or AdoptionRecordStatus.ItemUnmatched
            or AdoptionRecordStatus.ProviderReview => AdoptionRecordCategory.Unmatched,
        _ => throw new ArgumentOutOfRangeException(nameof(status))
    };
}
