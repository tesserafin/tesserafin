using System;
using System.Globalization;
using System.Text.Json;
using Tesserafin.Common.Configuration;
using Tesserafin.Common.Net;

namespace Tesserafin.Server.Core.Passkeys;

/// <summary>
/// A passkey belongs to a domain name, never to an address made of numbers (RFC-0012 §2). So people can use passkeys
/// once the server has a domain, on the pages of this domain.
/// </summary>
internal static class PasskeyDomain
{
    /// <summary>Gets the domain of the server.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The domain as a browser writes it, or <c>null</c> without one.</returns>
    public static string? Get(IConfigurationManager configuration)
    {
        var domain = configuration.GetNetworkConfiguration().Domain;
        return string.IsNullOrEmpty(domain) ? null : new IdnMapping().GetAscii(domain).ToLowerInvariant();
    }

    /// <summary>Gets the origin to expect in the answer of a browser.</summary>
    /// <param name="clientData">What the browser signed, with the origin of its page.</param>
    /// <param name="domain">The domain of the server.</param>
    /// <returns>The origin of the page if it is a page of the domain, on any port. Otherwise, one that it does not have.</returns>
    public static string GetExpectedOrigin(ReadOnlyMemory<byte> clientData, string domain)
    {
        try
        {
            using var document = JsonDocument.Parse(clientData);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("origin", out var origin)
                && origin.ValueKind == JsonValueKind.String
                && IsPageOf(origin.GetString()!, domain))
            {
                return origin.GetString()!;
            }
        }
        catch (JsonException)
        {
            // The check of the answer refuses it.
        }

        return Uri.UriSchemeHttps + Uri.SchemeDelimiter + domain;
    }

    private static bool IsPageOf(string origin, string domain)
        => Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            && string.Equals(uri.GetLeftPart(UriPartial.Authority), origin, StringComparison.OrdinalIgnoreCase)
            && string.Equals(uri.IdnHost, domain, StringComparison.OrdinalIgnoreCase)
            // Browsers take http://localhost for a secure page.
            && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && domain == "localhost"));
}
