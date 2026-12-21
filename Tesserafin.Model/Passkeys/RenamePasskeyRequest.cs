using System.ComponentModel.DataAnnotations;

namespace Tesserafin.Model.Passkeys;

/// <summary>A new name for a passkey.</summary>
public sealed class RenamePasskeyRequest
{
    /// <summary>Gets or sets the new name.</summary>
    [Required]
    [MinLength(1)]
    [MaxLength(64)]
    public string Name { get; set; } = string.Empty;
}
