using System;

namespace Tesserafin.Data.Entities;

/// <summary>
/// An import session (RFC-0010). It never stores the key of the source server or any password.
/// </summary>
public class AdoptionSession
{
    /// <summary>
    /// Gets or sets the session id.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the administrator who started the session.
    /// </summary>
    public Guid CreatedByUserId { get; set; }

    /// <summary>
    /// Gets or sets when the session was created, in UTC.
    /// </summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets when the session last changed, in UTC.
    /// </summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>
    /// Gets or sets the session state, as the numeric value of <c>AdoptionSessionState</c>.
    /// </summary>
    public int State { get; set; }

    /// <summary>
    /// Gets or sets the failure reason, as the numeric value of <c>AdoptionFailureReason</c>.
    /// </summary>
    public int? Failure { get; set; }

    /// <summary>
    /// Gets or sets the kind of the source server, as the numeric value of <c>AdoptionSource</c>.
    /// </summary>
    public int Source { get; set; }

    /// <summary>
    /// Gets or sets the source server address. It never contains credentials.
    /// </summary>
    public required string SourceUrl { get; set; }

    /// <summary>
    /// Gets or sets the source server id.
    /// </summary>
    public string? SourceServerId { get; set; }

    /// <summary>
    /// Gets or sets the source server name.
    /// </summary>
    public string? SourceServerName { get; set; }

    /// <summary>
    /// Gets or sets the source version.
    /// </summary>
    public string? SourceVersion { get; set; }

    /// <summary>
    /// Gets or sets the number of captured items.
    /// </summary>
    public int ItemCount { get; set; }

    /// <summary>
    /// Gets or sets the capture summary (accounts, libraries, suggested mapping), as JSON.
    /// </summary>
    public string? Summary { get; set; }

    /// <summary>
    /// Gets or sets the full capture, as gzip-compressed JSON.
    /// </summary>
#pragma warning disable CA1819 // Properties should not return arrays: an EF blob column, as BaseItemImageInfo.Blurhash.
    public byte[]? Capture { get; set; }
#pragma warning restore CA1819

    /// <summary>
    /// Gets or sets the confirmed mapping, as JSON.
    /// </summary>
    public string? Mapping { get; set; }

    /// <summary>
    /// Gets or sets the plan records, as gzip-compressed JSON.
    /// </summary>
#pragma warning disable CA1819 // Properties should not return arrays: an EF blob column, as BaseItemImageInfo.Blurhash.
    public byte[]? Plan { get; set; }
#pragma warning restore CA1819

    /// <summary>
    /// Gets or sets the plan summary, as JSON.
    /// </summary>
    public string? PlanSummary { get; set; }

    /// <summary>
    /// Gets or sets the SHA-256 digest of the plan.
    /// </summary>
    public string? PlanSha256 { get; set; }

    /// <summary>
    /// Gets or sets the digest of the plan that was applied.
    /// </summary>
    public string? AppliedPlanSha256 { get; set; }

    /// <summary>
    /// Gets or sets when the apply finished.
    /// </summary>
    public DateTime? AppliedAt { get; set; }

    /// <summary>
    /// Gets or sets when the rollback finished.
    /// </summary>
    public DateTime? RolledBackAt { get; set; }
}
