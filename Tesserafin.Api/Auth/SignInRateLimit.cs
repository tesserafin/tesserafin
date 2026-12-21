using System;
using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Common.Extensions;

namespace Tesserafin.Api.Auth;

/// <summary>
/// The per-address limits on anonymous sign-in endpoints (RFC-0012 D8, #619). Partitioned by the client address
/// as the server resolves it, after known proxies, so a reverse proxy does not put every client in one bucket.
/// </summary>
/// <remarks>
/// Two buckets. <see cref="Policy"/> covers every endpoint that tries a credential or starts a sign-in: password,
/// passkey, Quick Connect initiation and exchange, password reset. <see cref="PollingPolicy"/> covers the Quick
/// Connect state poll alone: a waiting client asks every two seconds, which would exhaust the sign-in bucket in
/// under a minute, and its secret is not guessable, so that bucket bounds load rather than guessing.
/// </remarks>
public static class SignInRateLimit
{
    /// <summary>The policy name for <c>[EnableRateLimiting]</c> on credential and sign-in endpoints.</summary>
    public const string Policy = "SignIn";

    /// <summary>The policy name for the Quick Connect state poll.</summary>
    public const string PollingPolicy = "SignInPolling";

    /// <summary>Requests one address may make in a window, across every endpoint of <see cref="Policy"/>.</summary>
    public const int PermitsPerWindow = 20;

    /// <summary>Polls one address may make in a window: five devices waiting behind one NAT, polling every two seconds.</summary>
    public const int PollingPermitsPerWindow = 150;

    /// <summary>Configuration key overriding <see cref="PermitsPerWindow"/>.</summary>
    public const string PermitsPerWindowKey = "SignInRateLimit:PermitsPerWindow";

    /// <summary>Configuration key overriding <see cref="PollingPermitsPerWindow"/>.</summary>
    public const string PollingPermitsPerWindowKey = "SignInRateLimit:PollingPermitsPerWindow";

    /// <summary>The window length.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    /// <summary>Registers both policies; anything over a limit gets 429 with <c>Retry-After</c>.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddSignInRateLimit(this IServiceCollection services)
        => services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = ((int)Window.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                return default;
            };
            options.AddPolicy(Policy, context => PerAddress(context, PermitsPerWindowKey, PermitsPerWindow));
            options.AddPolicy(PollingPolicy, context => PerAddress(context, PollingPermitsPerWindowKey, PollingPermitsPerWindow));
        });

    private static RateLimitPartition<string> PerAddress(HttpContext context, string key, int defaultPermits)
    {
        var configured = context.RequestServices.GetService<IConfiguration>()?.GetValue<int?>(key);
        var permits = configured is > 0 ? configured.Value : defaultPermits;
        return RateLimitPartition.GetFixedWindowLimiter(
            context.GetNormalizedRemoteIP().ToString(),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = Window, QueueLimit = 0 });
    }
}
