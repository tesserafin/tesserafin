using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Tesserafin.Common.Configuration;
using Tesserafin.Common.Extensions;
using Tesserafin.Model.IO;
using Tesserafin.Model.Users;

namespace Tesserafin.Server.Implementations.Users;

/// <summary>
/// The PIN codes that give access to an account again when its password is lost. A code is written in a file of the
/// server, where only the person who runs it can read it.
/// </summary>
public class PasswordResetPins
{
    private const string FilePrefix = "passwordreset";

    private readonly string _folder;

    /// <summary>
    /// Initializes a new instance of the <see cref="PasswordResetPins"/> class.
    /// </summary>
    /// <param name="applicationPaths">The folders of the server.</param>
    public PasswordResetPins(IApplicationPaths applicationPaths)
    {
        ArgumentNullException.ThrowIfNull(applicationPaths);
        _folder = applicationPaths.ProgramDataPath;
    }

    /// <summary>
    /// Writes a new code for a user. The answer is the same when there is no such user.
    /// </summary>
    /// <param name="enteredUsername">The name that was entered.</param>
    /// <param name="username">The name of the user to write a code for, or <c>null</c> to write none.</param>
    /// <returns>Where the code is, and until when it can be used.</returns>
    public async Task<ForgotPasswordResult> CreateAsync(string enteredUsername, string? username)
    {
        ArgumentNullException.ThrowIfNull(enteredUsername);

        var expirationDate = DateTime.UtcNow.AddMinutes(30);
        var usernameHash = enteredUsername.ToUpperInvariant().GetMD5().ToString("N", CultureInfo.InvariantCulture);
        var path = Path.Combine(_folder, FilePrefix + usernameHash + ".json");

        if (username is not null)
        {
            var file = AsyncFile.Create(path);
            await using (file.ConfigureAwait(false))
            {
                var pin = new PasswordResetPin(
                    BitConverter.ToString(RandomNumberGenerator.GetBytes(4)),
                    username,
                    path,
                    expirationDate);
                await JsonSerializer.SerializeAsync(file, pin).ConfigureAwait(false);
            }
        }

        return new ForgotPasswordResult
        {
            Action = ForgotPasswordAction.PinCode,
            PinExpirationDate = expirationDate,
            PinFile = path
        };
    }

    /// <summary>
    /// Uses a code. Codes that are too old are deleted on the way.
    /// </summary>
    /// <param name="enteredPin">The code that was entered.</param>
    /// <param name="resetPassword">Resets the password of the user with the given name.</param>
    /// <returns>The names of the users whose password was reset.</returns>
    public async Task<IReadOnlyList<string>> RedeemAsync(string enteredPin, Func<string, Task> resetPassword)
    {
        ArgumentNullException.ThrowIfNull(enteredPin);
        ArgumentNullException.ThrowIfNull(resetPassword);

        var users = new List<string>();
        foreach (var path in Directory.GetFiles(_folder, FilePrefix + "*"))
        {
            PasswordResetPin pin;
            var file = AsyncFile.OpenRead(path);
            await using (file.ConfigureAwait(false))
            {
                pin = await JsonSerializer.DeserializeAsync<PasswordResetPin>(file).ConfigureAwait(false)
                    ?? throw new ResourceNotFoundException($"Provided path ({path}) is not valid.");
            }

            if (pin.ExpirationDate < DateTime.UtcNow)
            {
                File.Delete(path);
            }
            else if (string.Equals(WithoutDashes(pin.Pin), WithoutDashes(enteredPin), StringComparison.Ordinal))
            {
                await resetPassword(pin.UserName).ConfigureAwait(false);
                users.Add(pin.UserName);
                File.Delete(path);
            }
        }

        return users;
    }

    private static string WithoutDashes(string pin) => pin.Replace("-", string.Empty, StringComparison.Ordinal);

    private sealed record PasswordResetPin(string Pin, string UserName, string PinFile, DateTime ExpirationDate);
}
