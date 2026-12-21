using System;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.Model.Configuration;

namespace Tesserafin.Model.Passkeys;

/// <summary>
/// The relying-party rules of RFC-0012 §2 and §4.2: a passkey is bound to a domain name, never an IP address,
/// and is only offered to origins on that domain.
/// </summary>
public static class PasskeyRelyingParty
{
    /// <summary>Checks that a relying-party id is a domain name a browser accepts.</summary>
    /// <param name="relyingPartyId">The candidate id, for example <c>media.example.org</c>.</param>
    /// <returns><c>null</c> when valid, otherwise why it is refused.</returns>
    public static string? ValidateRelyingPartyId(string? relyingPartyId)
    {
        if (string.IsNullOrWhiteSpace(relyingPartyId))
        {
            return "A passkey domain is required to enable passkeys.";
        }

        if (!string.Equals(relyingPartyId, relyingPartyId.Trim().ToLowerInvariant(), StringComparison.Ordinal))
        {
            return "The passkey domain must be a lower-case host name, without spaces.";
        }

        return Uri.CheckHostName(relyingPartyId) switch
        {
            UriHostNameType.Dns when relyingPartyId.Contains('.', StringComparison.Ordinal)
                || string.Equals(relyingPartyId, "localhost", StringComparison.Ordinal) => null,
            UriHostNameType.IPv4 or UriHostNameType.IPv6 => "Passkeys cannot be bound to an IP address: use the server's domain name.",
            _ => "The passkey domain must be a host name such as media.example.org."
        };
    }

    /// <summary>Checks that an origin may present passkeys bound to <paramref name="relyingPartyId"/>.</summary>
    /// <param name="origin">The origin, scheme, host and optional port, for example <c>https://media.example.org:8920</c>.</param>
    /// <param name="relyingPartyId">A valid relying-party id.</param>
    /// <returns><c>null</c> when valid, otherwise why it is refused.</returns>
    public static string? ValidateOrigin(string origin, string relyingPartyId)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            || uri.IsFile
            || !string.Equals(uri.GetLeftPart(UriPartial.Authority), origin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
        {
            return $"\"{origin}\" is not an origin (scheme, host and optional port, no path).";
        }

        var host = uri.IdnHost;
        var sameSite = string.Equals(host, relyingPartyId, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + relyingPartyId, StringComparison.OrdinalIgnoreCase);
        if (!sameSite)
        {
            return $"\"{origin}\" is not on the passkey domain {relyingPartyId}.";
        }

        var secure = uri.Scheme == Uri.UriSchemeHttps
            || (uri.Scheme == Uri.UriSchemeHttp && string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase));
        return secure ? null : $"\"{origin}\" must use https: browsers only offer passkeys to secure pages.";
    }

    /// <summary>Validates the passkey settings of a configuration about to be saved.</summary>
    /// <param name="configuration">The new configuration.</param>
    /// <returns>The reasons it is refused, empty when valid.</returns>
    public static IReadOnlyList<string> Validate(ServerConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var errors = new List<string>();
        var rpId = configuration.PasskeyRelyingPartyId;
        if (configuration.PasskeysEnabled || !string.IsNullOrEmpty(rpId))
        {
            var rpError = ValidateRelyingPartyId(rpId);
            if (rpError is not null)
            {
                errors.Add(rpError);
                return errors;
            }

            errors.AddRange(configuration.PasskeyAllowedOrigins
                .Select(o => ValidateOrigin(o, rpId!))
                .OfType<string>());
        }

        return errors;
    }

    /// <summary>Gets the origins allowed to use passkeys: the explicit list, or <c>https://</c> on the domain itself.</summary>
    /// <param name="configuration">A configuration that passed <see cref="Validate"/> with passkeys enabled.</param>
    /// <returns>The allowed origins, without trailing slash.</returns>
    public static IReadOnlySet<string> AllowedOrigins(ServerConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var origins = configuration.PasskeyAllowedOrigins.Length > 0
            ? configuration.PasskeyAllowedOrigins.Select(o => o.TrimEnd('/'))
            : [(string.Equals(configuration.PasskeyRelyingPartyId, "localhost", StringComparison.Ordinal) ? "http://" : "https://") + configuration.PasskeyRelyingPartyId];
        return origins.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Gets a value indicating whether passkeys are on and usable with these settings.</summary>
    /// <param name="configuration">The server configuration.</param>
    /// <returns><c>true</c> when passkey endpoints should answer.</returns>
    public static bool IsActive(ServerConfiguration configuration)
        => configuration is not null && configuration.PasskeysEnabled && Validate(configuration).Count == 0;
}
