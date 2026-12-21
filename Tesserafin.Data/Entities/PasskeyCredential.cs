using System;

namespace Tesserafin.Data.Entities;

/// <summary>A WebAuthn public key a person registered to sign in without their password (RFC-0012).</summary>
public sealed class PasskeyCredential
{
    /// <summary>Gets the id the API exposes.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the owner.</summary>
    public required Guid UserId { get; init; }

#pragma warning disable CA1819 // Properties should not return arrays: EF blob columns, as BaseItemImageInfo.Blurhash.
    /// <summary>Gets the credential id the authenticator chose. Never logged.</summary>
    public required byte[] CredentialId { get; init; }

    /// <summary>Gets the COSE-encoded public key.</summary>
    public required byte[] PublicKey { get; init; }

    /// <summary>
    /// Gets the WebAuthn user handle: random bytes shared by every passkey of one person, never their user id.
    /// </summary>
    public required byte[] UserHandle { get; init; }
#pragma warning restore CA1819

    /// <summary>Gets or sets the last signature counter seen.</summary>
    public uint SignCount { get; set; }

    /// <summary>Gets the transports the authenticator reported, comma separated, for display hints only.</summary>
    public string? Transports { get; init; }

    /// <summary>Gets the authenticator model.</summary>
    public Guid AaGuid { get; init; }

    /// <summary>Gets a value indicating whether the passkey may be synced between devices.</summary>
    public bool BackupEligible { get; init; }

    /// <summary>Gets or sets a value indicating whether the passkey is currently synced.</summary>
    public bool BackedUp { get; set; }

    /// <summary>Gets or sets the name the person gave it.</summary>
    public required string Name { get; set; }

    /// <summary>Gets the registration date, in UTC.</summary>
    public required DateTime CreatedAt { get; init; }

    /// <summary>Gets or sets the last sign-in date, in UTC.</summary>
    public DateTime? LastUsedAt { get; set; }

    /// <summary>Gets or sets the device name of the last sign-in.</summary>
    public string? LastUsedDeviceName { get; set; }
}
