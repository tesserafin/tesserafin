using System;

namespace Tesserafin.Model.Passkeys;

/// <summary>A registered passkey as people and administrators see it. Never carries the key or the credential id.</summary>
/// <param name="Id">The passkey id.</param>
/// <param name="Name">The name the person gave it.</param>
/// <param name="Model">The authenticator model when known, for example <c>iCloud Keychain</c>.</param>
/// <param name="IsSynced">Whether the passkey is synced between the person's devices.</param>
/// <param name="CreatedAt">Registration date, UTC.</param>
/// <param name="LastUsedAt">Last sign-in date, UTC.</param>
/// <param name="LastUsedDeviceName">Device name of the last sign-in.</param>
public sealed record PasskeyDto(
    Guid Id,
    string Name,
    string? Model,
    bool IsSynced,
    DateTime CreatedAt,
    DateTime? LastUsedAt,
    string? LastUsedDeviceName);
