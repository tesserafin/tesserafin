using System;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace Tesserafin.Model.Passkeys;

/// <summary>The browser's answer to a registration ceremony.</summary>
public sealed class RegisterPasskeyRequest
{
    /// <summary>Gets or sets the ceremony being answered.</summary>
    [Required]
    public Guid CeremonyId { get; set; }

    /// <summary>Gets or sets the new credential, as <c>PublicKeyCredential.toJSON()</c> returns it.</summary>
    [Required]
    public JsonElement Credential { get; set; }

    /// <summary>Gets or sets the name to give the passkey. Defaults to its model or the device name.</summary>
    [MaxLength(64)]
    public string? Name { get; set; }
}
