using System;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace Tesserafin.Model.Passkeys;

/// <summary>The browser's answer to a passkey sign-in ceremony.</summary>
public sealed class AuthenticateWithPasskeyRequest
{
    /// <summary>Gets or sets the ceremony being answered.</summary>
    [Required]
    public Guid CeremonyId { get; set; }

    /// <summary>Gets or sets the assertion, as <c>PublicKeyCredential.toJSON()</c> returns it.</summary>
    [Required]
    public JsonElement Credential { get; set; }
}
