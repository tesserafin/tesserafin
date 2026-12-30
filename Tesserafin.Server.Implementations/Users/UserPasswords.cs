using System;
using System.Globalization;
using Tesserafin.Data.Entities;
using Tesserafin.Model.Cryptography;

namespace Tesserafin.Server.Implementations.Users;

/// <summary>
/// Checks the password of a user, and makes the hash that is stored.
/// </summary>
public class UserPasswords
{
    private readonly ICryptoProvider _cryptoProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="UserPasswords"/> class.
    /// </summary>
    /// <param name="cryptoProvider">The cryptography provider.</param>
    public UserPasswords(ICryptoProvider cryptoProvider)
    {
        _cryptoProvider = cryptoProvider;
    }

    /// <summary>
    /// Says whether a password is the one of a user. A user may have none: only an empty password is then right.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="password">The password that was entered.</param>
    /// <returns><c>true</c> if the password is right.</returns>
    public bool Matches(User user, string? password)
    {
        ArgumentNullException.ThrowIfNull(user);

        return string.IsNullOrEmpty(user.Password)
            ? string.IsNullOrEmpty(password)
            : _cryptoProvider.Verify(PasswordHash.Parse(user.Password), password);
    }

    /// <summary>
    /// Says whether the stored hash was made in another way than the one used today.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <returns><c>true</c> if the password must be hashed again.</returns>
    public bool IsOutdated(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (string.IsNullOrEmpty(user.Password))
        {
            return false;
        }

        var hash = PasswordHash.Parse(user.Password);
        return !string.Equals(hash.Id, _cryptoProvider.DefaultHashMethod, StringComparison.Ordinal)
            || !hash.Parameters.TryGetValue("iterations", out var iterations)
            || !string.Equals(iterations, Constants.DefaultIterations.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>
    /// Makes the hash to store for a password.
    /// </summary>
    /// <param name="password">The password.</param>
    /// <returns>The hash, or <c>null</c> for an empty password.</returns>
    public string? Hash(string? password)
        => string.IsNullOrEmpty(password) ? null : _cryptoProvider.CreatePasswordHash(password).ToString();
}
