using System;

namespace Tesserafin.Model.Adoption;

/// <summary>
/// The plan of one Jellyfin account.
/// </summary>
public sealed class AdoptionPlanAccountDto
{
    /// <summary>
    /// Gets or sets the Jellyfin user id.
    /// </summary>
    public required string SourceUserId { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin user name.
    /// </summary>
    public required string SourceName { get; set; }

    /// <summary>
    /// Gets or sets the action.
    /// </summary>
    public AdoptionUserAction Action { get; set; }

    /// <summary>
    /// Gets or sets the existing Tesserafin account, with <see cref="AdoptionUserAction.Map"/>.
    /// </summary>
    public Guid? TargetUserId { get; set; }

    /// <summary>
    /// Gets or sets the name of the account to create, with <see cref="AdoptionUserAction.Create"/>.
    /// </summary>
    public string? NewAccountName { get; set; }

    /// <summary>
    /// Gets or sets the number of records to import.
    /// </summary>
    public int Import { get; set; }

    /// <summary>
    /// Gets or sets the number of ignored records.
    /// </summary>
    public int Ignored { get; set; }

    /// <summary>
    /// Gets or sets the number of conflicting records.
    /// </summary>
    public int Conflict { get; set; }

    /// <summary>
    /// Gets or sets the number of unmatched records.
    /// </summary>
    public int Unmatched { get; set; }
}
