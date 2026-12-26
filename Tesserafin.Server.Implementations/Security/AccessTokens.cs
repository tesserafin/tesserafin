using System;
using System.Security.Cryptography;
using System.Text;

namespace Tesserafin.Server.Implementations.Security;

/// <summary>
/// The tokens that devices and API keys sign in with. The database keeps their hash only: reading it, or a
/// backup of it, opens no session. They are random enough for a plain hash: there is nothing to guess.
/// </summary>
internal static class AccessTokens
{
    /// <summary>
    /// Creates a token of 256 random bits.
    /// </summary>
    /// <returns>The token.</returns>
    public static string Create() => RandomNumberGenerator.GetHexString(64, lowercase: true);

    /// <summary>
    /// Gets what the database keeps of a token.
    /// </summary>
    /// <param name="token">The token.</param>
    /// <returns>The hash.</returns>
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
