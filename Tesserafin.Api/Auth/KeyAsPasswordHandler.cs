using System;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tesserafin.Controller.Net;
using Tesserafin.Controller.Security;
using Tesserafin.Data.Enums;

namespace Tesserafin.Api.Auth;

/// <summary>
/// Accepts the key of an application as a password. Sonarr, Radarr and their like have a user name and a password
/// for a webhook, and no other place for a secret that everybody finds.
/// </summary>
/// <remarks>
/// Only a policy that names this scheme reads it. Elsewhere a password in the header stays what it was: something
/// for the proxy in front of the server.
/// </remarks>
public class KeyAsPasswordHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly IAuthenticationManager _keys;

    /// <summary>
    /// Initializes a new instance of the <see cref="KeyAsPasswordHandler"/> class.
    /// </summary>
    /// <param name="keys">The keys of the applications.</param>
    /// <param name="options">Options monitor.</param>
    /// <param name="logger">The logger factory.</param>
    /// <param name="encoder">The url encoder.</param>
    public KeyAsPasswordHandler(
        IAuthenticationManager keys,
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
        _keys = keys;
    }

    /// <inheritdoc />
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (ReadPassword() is not { Length: > 0 } password
            || await _keys.FindApiKey(password).ConfigureAwait(false) is not { } key)
        {
            return AuthenticateResult.NoResult();
        }

        var isUnlimited = key.Access == ApiKeyAccess.Everything;
        var principal = AuthorizationInfoPrincipal.CreatePrincipal(
            new AuthorizationInfo
            {
                IsAuthenticated = true,
                Client = key.AppName,
                IsApiKey = isUnlimited,
                LimitedTo = isUnlimited ? null : key.Access
            },
            Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }

    private string? ReadPassword()
    {
        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header)
            || !string.Equals(header.Scheme, "Basic", StringComparison.OrdinalIgnoreCase)
            || header.Parameter is null)
        {
            return null;
        }

        var bytes = new byte[header.Parameter.Length];
        return Convert.TryFromBase64String(header.Parameter, bytes, out var length)
            && Encoding.UTF8.GetString(bytes, 0, length).Split(':', 2) is [_, var password]
            ? password
            : null;
    }
}
