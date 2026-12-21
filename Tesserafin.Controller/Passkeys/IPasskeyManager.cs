using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Model.Passkeys;

namespace Tesserafin.Controller.Passkeys;

/// <summary>
/// Registers and manages passkeys (RFC-0012). Registration throws <c>ResourceNotFoundException</c> while passkeys are off;
/// listing, renaming and deleting keep working so stored passkeys can still be removed (§4.6).
/// </summary>
public interface IPasskeyManager
{
    /// <summary>Gets a value indicating whether passkeys are enabled and configured.</summary>
    bool IsActive { get; }

    /// <summary>Starts registering a passkey for a person.</summary>
    /// <param name="userId">The person, who is signed in.</param>
    /// <returns>The creation options for the browser.</returns>
    PasskeyCeremony BeginRegistration(Guid userId);

    /// <summary>Verifies the browser's new credential and stores it.</summary>
    /// <param name="userId">The person, who must be the one the ceremony started for.</param>
    /// <param name="ceremonyId">The ceremony being answered; consumed whatever the outcome.</param>
    /// <param name="credential">The credential JSON.</param>
    /// <param name="name">The name to give it, or <c>null</c> for a default.</param>
    /// <param name="deviceName">The device registering it, for the default name.</param>
    /// <param name="cancellationToken">Cancels the verification.</param>
    /// <returns>The stored passkey.</returns>
    /// <exception cref="ArgumentException">The ceremony is unknown, expired or not this person's, or the credential does not verify.</exception>
    Task<PasskeyDto> CompleteRegistrationAsync(Guid userId, Guid ceremonyId, JsonElement credential, string? name, string? deviceName, CancellationToken cancellationToken);

    /// <summary>Starts a passkey sign-in: discoverable, so no username is asked and none is revealed.</summary>
    /// <returns>The request options for <c>navigator.credentials.get</c>.</returns>
    PasskeyCeremony BeginSignIn();

    /// <summary>
    /// Verifies a passkey assertion. A failure for a known passkey counts against its owner as a wrong password does.
    /// The person's policy is not checked here.
    /// </summary>
    /// <param name="ceremonyId">The ceremony being answered; consumed whatever the outcome.</param>
    /// <param name="credential">The assertion JSON.</param>
    /// <param name="deviceName">The device signing in, recorded as the passkey's last device.</param>
    /// <param name="remoteEndPoint">The client address.</param>
    /// <param name="cancellationToken">Cancels the verification.</param>
    /// <returns>Who signed in, with which passkey.</returns>
    /// <exception cref="Authentication.AuthenticationException">The assertion does not prove anyone; the message never says why.</exception>
    Task<PasskeySignIn> VerifySignInAsync(Guid ceremonyId, JsonElement credential, string? deviceName, string remoteEndPoint, CancellationToken cancellationToken);

    /// <summary>Lists a person's passkeys, most recently created first.</summary>
    /// <param name="userId">The person.</param>
    /// <returns>The passkeys.</returns>
    IReadOnlyList<PasskeyDto> GetPasskeys(Guid userId);

    /// <summary>Renames one of a person's passkeys.</summary>
    /// <param name="userId">The owner.</param>
    /// <param name="passkeyId">The passkey.</param>
    /// <param name="name">The new name.</param>
    /// <returns>The renamed passkey.</returns>
    PasskeyDto Rename(Guid userId, Guid passkeyId, string name);

    /// <summary>Deletes one of a person's passkeys.</summary>
    /// <param name="userId">The owner.</param>
    /// <param name="passkeyId">The passkey.</param>
    void Delete(Guid userId, Guid passkeyId);

    /// <summary>Deletes all of a person's passkeys.</summary>
    /// <param name="userId">The owner.</param>
    /// <returns>How many were deleted.</returns>
    int DeleteAll(Guid userId);
}
