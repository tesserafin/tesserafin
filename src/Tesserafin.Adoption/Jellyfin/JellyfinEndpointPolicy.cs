using System;
using System.Net;
using System.Net.Sockets;
using Tesserafin.Controller.Adoption;

namespace Tesserafin.Adoption.Jellyfin;

/// <summary>
/// Validates the Jellyfin address and API key before anything is sent.
/// </summary>
/// <remarks>
/// Plain HTTP is accepted only for addresses that cannot be on the public internet: loopback,
/// private, link-local and unique-local IP literals, <c>localhost</c>, single-label names (such as a
/// Docker service name) and the <c>.local</c>, <c>.lan</c>, <c>.internal</c> and <c>.home.arpa</c>
/// suffixes. Anything else needs HTTPS, so the key never crosses the internet in clear.
/// </remarks>
internal static class JellyfinEndpointPolicy
{
    private static readonly string[] _privateSuffixes = [".local", ".lan", ".internal", ".home.arpa"];

    /// <summary>
    /// Parses and checks a Jellyfin server address.
    /// </summary>
    /// <param name="serverUrl">The address the administrator entered.</param>
    /// <returns>The base address, without a trailing slash.</returns>
    /// <exception cref="AdoptionRequestException">The address is refused.</exception>
    public static Uri ParseServerUrl(string? serverUrl)
    {
        if (string.IsNullOrWhiteSpace(serverUrl)
            || serverUrl.Length > 2048
            || !Uri.TryCreate(serverUrl.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new AdoptionRequestException("source-url-invalid");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new AdoptionRequestException("source-url-invalid");
        }

        if (uri.Scheme == Uri.UriSchemeHttp && !IsPrivateHost(uri))
        {
            throw new AdoptionRequestException("source-url-https-required");
        }

        return new Uri(uri.GetLeftPart(UriPartial.Path).TrimEnd('/'), UriKind.Absolute);
    }

    /// <summary>
    /// Checks the shape of an API key. The key itself is never echoed.
    /// </summary>
    /// <param name="apiKey">The key.</param>
    /// <returns>The trimmed key.</returns>
    /// <exception cref="AdoptionRequestException">The key is empty or malformed.</exception>
    public static string ValidateApiKey(string? apiKey)
    {
        var key = apiKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 256)
        {
            throw new AdoptionRequestException("source-key-invalid");
        }

        foreach (var c in key)
        {
            if (char.IsControl(c) || c == '"' || c == '\\' || char.IsWhiteSpace(c))
            {
                throw new AdoptionRequestException("source-key-invalid");
            }
        }

        return key;
    }

    /// <summary>
    /// Returns the <c>Authorization</c> header value for a key. Jellyfin 12.0 disables the legacy
    /// <c>X-Emby-Token</c> header and <c>api_key</c> query by default.
    /// </summary>
    /// <param name="apiKey">A validated key.</param>
    /// <returns>The header value.</returns>
    public static string AuthorizationHeader(string apiKey) => "MediaBrowser Token=\"" + apiKey + "\"";

    private static bool IsPrivateHost(Uri uri)
    {
        if (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6
            && IPAddress.TryParse(uri.IdnHost.Trim('[', ']'), out var address))
        {
            return IsPrivateAddress(address);
        }

        var host = uri.IdnHost.TrimEnd('.');
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || !host.Contains('.', StringComparison.Ordinal))
        {
            return true;
        }

        foreach (var suffix in _privateSuffixes)
        {
            if (host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPrivateAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
        }

        return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;
    }
}
