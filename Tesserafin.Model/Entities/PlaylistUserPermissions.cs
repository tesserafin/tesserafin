using System;

namespace Tesserafin.Model.Entities;

/// <summary>
/// The permission of a user on a playlist.
/// </summary>
public class PlaylistUserPermissions
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PlaylistUserPermissions"/> class.
    /// </summary>
    /// <param name="userId">The user id.</param>
    /// <param name="canEdit">Edit permission.</param>
    public PlaylistUserPermissions(Guid userId, bool canEdit = false)
    {
        UserId = userId;
        CanEdit = canEdit;
    }

    /// <summary>
    /// Gets or sets the user id.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user has edit permissions.
    /// </summary>
    public bool CanEdit { get; set; }
}
