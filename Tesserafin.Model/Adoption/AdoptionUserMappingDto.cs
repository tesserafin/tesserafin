using System;

namespace Tesserafin.Model.Adoption;

/// <summary>
/// What happens to one Jellyfin account.
/// </summary>
public sealed class AdoptionUserMappingDto
{
    /// <summary>
    /// Gets or sets the Jellyfin user id.
    /// </summary>
    public required string SourceUserId { get; set; }

    /// <summary>
    /// Gets or sets the action.
    /// </summary>
    public AdoptionUserAction Action { get; set; }

    /// <summary>
    /// Gets or sets the existing Tesserafin account. Required with <see cref="AdoptionUserAction.Map"/>.
    /// </summary>
    public Guid? TargetUserId { get; set; }

    /// <summary>
    /// Gets or sets the name of the account to create. Required with <see cref="AdoptionUserAction.Create"/>.
    /// </summary>
    public string? NewAccountName { get; set; }
}
