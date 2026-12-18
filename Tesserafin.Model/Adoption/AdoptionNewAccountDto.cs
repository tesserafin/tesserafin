using System;
using System.Collections.Generic;

namespace Tesserafin.Model.Adoption;

/// <summary>
/// What an account the import creates starts with. Never stored: the password only sets the
/// account's password.
/// </summary>
public sealed class AdoptionNewAccountDto
{
    /// <summary>
    /// Gets or sets the Jellyfin account the new account replaces.
    /// </summary>
    public required string SourceUserId { get; set; }

    /// <summary>
    /// Gets or sets the new account's password: at least eight characters, and different for each account.
    /// </summary>
    public required string Password { get; set; }

    /// <summary>
    /// Gets or sets the libraries the new account may see. Empty: none.
    /// </summary>
    public IReadOnlyList<Guid> LibraryIds { get; set; } = [];
}
