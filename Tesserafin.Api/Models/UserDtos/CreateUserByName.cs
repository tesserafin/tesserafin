using System.ComponentModel.DataAnnotations;

namespace Tesserafin.Api.Models.UserDtos;

/// <summary>
/// The create user by name request body.
/// </summary>
public class CreateUserByName
{
    /// <summary>
    /// Gets or sets a value indicating whether the user must change their password at sign-in.
    /// </summary>
    public bool MustUpdatePassword { get; set; }

    /// <summary>
    /// Gets or sets the username.
    /// </summary>
    [Required]
    public required string Name { get; set; }

    /// <summary>
    /// Gets or sets the password.
    /// </summary>
    public string? Password { get; set; }
}
