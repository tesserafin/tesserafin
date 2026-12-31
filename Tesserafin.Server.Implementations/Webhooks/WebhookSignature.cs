using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Tesserafin.Server.Implementations.Webhooks;

/// <summary>
/// The signature of the <see href="https://www.standardwebhooks.com">Standard Webhooks</see>, version 1.
/// </summary>
internal static class WebhookSignature
{
    private const string SecretPrefix = "whsec_";

    /// <summary>
    /// Makes a new key.
    /// </summary>
    /// <returns>The key, as the application has to be given it.</returns>
    public static string CreateSecret()
        => SecretPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// Signs a message.
    /// </summary>
    /// <param name="secret">The key.</param>
    /// <param name="id">The id of the message.</param>
    /// <param name="timestamp">When it is sent, in seconds of Unix time.</param>
    /// <param name="body">The message, byte for byte.</param>
    /// <returns>The value of the header.</returns>
    public static string Sign(string secret, string id, long timestamp, byte[] body)
    {
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, Convert.FromBase64String(secret[SecretPrefix.Length..]));
        hmac.AppendData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{id}.{timestamp}.")));
        hmac.AppendData(body);
        return "v1," + Convert.ToBase64String(hmac.GetHashAndReset());
    }
}
