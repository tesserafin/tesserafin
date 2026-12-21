using System;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Common.Extensions;

namespace Tesserafin.Api.Auth;

/// <summary>
/// The per-address limit on anonymous sign-in endpoints (RFC-0012 D8). Partitioned by the client address as the
/// server resolves it, after known proxies, so a reverse proxy does not put every client in one bucket.
/// </summary>
public static class SignInRateLimit
{
    /// <summary>The policy name for <c>[EnableRateLimiting]</c>.</summary>
    public const string Policy = "SignIn";

    /// <summary>Requests one address may make in a window, across every endpoint of the policy.</summary>
    public const int PermitsPerWindow = 20;

    /// <summary>The window length.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    /// <summary>Registers the policy; anything over the limit gets 429 with <c>Retry-After</c>.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddSignInRateLimit(this IServiceCollection services)
        => services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = ((int)Window.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
                return default;
            };
            options.AddPolicy(Policy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.GetNormalizedRemoteIP().ToString(),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = PermitsPerWindow, Window = Window, QueueLimit = 0 }));
        });
}
