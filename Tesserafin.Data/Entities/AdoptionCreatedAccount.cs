using System;

namespace Tesserafin.Data.Entities;

/// <summary>
/// An account a Jellyfin import creates. Written before the account so a restart can tell its own
/// account from someone else's. Holds no password.
/// </summary>
public class AdoptionCreatedAccount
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
    /// Gets or sets the new account's name.
    /// </summary>
    public required string Name { get; set; }

    /// <summary>
    /// Gets or sets the Tesserafin account, once created.
    /// </summary>
    public Guid? UserId { get; set; }

    /// <summary>
    /// Gets or sets when the account was created.
    /// </summary>
    public DateTime? CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets the <c>AdoptionRollbackOutcome</c>, once rolled back.
    /// </summary>
    public int? RollbackOutcome { get; set; }
}
