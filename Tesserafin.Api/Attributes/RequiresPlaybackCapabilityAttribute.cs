using System;
using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Api.Auth.PlaybackCapabilityPolicy;
using Tesserafin.Api.Constants;
using Tesserafin.Controller.Net.PlaybackCredentials;

namespace Tesserafin.Api.Attributes;

/// <summary>
/// Narrows a media route to one playback-capability scope, and to the item and media source the
/// route itself names (#153).
/// </summary>
/// <remarks>
/// WHY THIS IS SEPARATE FROM AUTHENTICATION. Authentication proves the presented value is a live
/// capability belonging to a live session. Only the route knows which scope it is, which item it is
/// for and which media source. Deciding both in one place would mean the authentication layer
/// guessing a demand, and a guess that is too wide accepts a subtitle capability for a video
/// stream while a guess that is too narrow rejects a fallback font outright.
///
/// WHAT IT DOES TO A REQUEST WITH A TOKEN IN ITS HEADER. Nothing: this filter only constrains a
/// principal that a capability authenticated.
/// </remarks>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class RequiresPlaybackCapabilityAttribute : Attribute, IAsyncAuthorizationFilter
{
    private readonly PlaybackCapabilityScope _scope;
    private readonly string? _itemRouteKey;
    private readonly string? _mediaSourceRouteKey;
    private readonly string? _playSessionRouteKey;

    /// <summary>
    /// Initializes a new instance of the <see cref="RequiresPlaybackCapabilityAttribute"/> class.
    /// </summary>
    /// <param name="scope">The single scope this route demands.</param>
    /// <param name="itemRouteKey">The route or query key naming the item, if the route names one.</param>
    /// <param name="mediaSourceRouteKey">The route or query key naming the media source, if the route names one.</param>
    /// <param name="playSessionRouteKey">The query key naming the play session, if the route exposes one.</param>
    public RequiresPlaybackCapabilityAttribute(
        PlaybackCapabilityScope scope,
        string? itemRouteKey = null,
        string? mediaSourceRouteKey = null,
        string? playSessionRouteKey = null)
    {
        _scope = scope;
        _itemRouteKey = itemRouteKey;
        _mediaSourceRouteKey = mediaSourceRouteKey;
        _playSessionRouteKey = playSessionRouteKey;
    }

    /// <summary>
    /// Gets the single scope this route demands. Public so the boundary can be asserted route by
    /// route without booting a server: "a capability reaches media and nothing else" is a property
    /// of the route table, and a request-level test can only sample it.
    /// </summary>
    public PlaybackCapabilityScope Scope => _scope;

    /// <summary>
    /// Gets the route or query key naming the item, or null for a route that names none.
    /// </summary>
    public string? ItemRouteKey => _itemRouteKey;

    /// <summary>
    /// Gets the route or query key naming the media source, or null for a route that names none.
    /// </summary>
    public string? MediaSourceRouteKey => _mediaSourceRouteKey;

    /// <summary>
    /// Gets the query key naming the play session, or null for a route that exposes none.
    /// </summary>
    public string? PlaySessionRouteKey => _playSessionRouteKey;

    /// <inheritdoc />
    public System.Threading.Tasks.Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var presented = context.HttpContext.Request.Query[PlaybackCapabilityAuthenticationHandler.QueryKey].ToString();
        if (string.IsNullOrEmpty(presented))
        {
            // No capability was presented, so there is nothing to narrow. Whatever authenticated
            // this request already satisfied the policy.
            return System.Threading.Tasks.Task.CompletedTask;
        }

        var credentialService = context.HttpContext.RequestServices.GetRequiredService<IPlaybackCredentialService>();
        var itemId = ReadGuid(context, _itemRouteKey);
        var mediaSourceId = ReadString(context, _mediaSourceRouteKey);
        var validation = credentialService.ValidateCapability(
            presented,
            new PlaybackCapabilityDemand(
                _scope,
                itemId,
                mediaSourceId,
                ReadString(context, _playSessionRouteKey)));

        if (!validation.IsValid)
        {
            // One undifferentiated refusal. Scope, item, media source and session mismatches all
            // answer the same way, so a caller cannot use the response to map what a capability is
            // bound to.
            context.Result = new UnauthorizedResult();
            return System.Threading.Tasks.Task.CompletedTask;
        }

        // #301. A capability beside a durable credential of anyone else is a contradiction, not a
        // merge: answering it used to start a job owned by the capability's user and the token's
        // device, which neither of them could stop. Same undifferentiated refusal, no exemption for
        // a role. The capability alone is still honoured, as the bearer value it is.
        if (ContradictsDurableCredential(context.HttpContext.User, validation.UserId))
        {
            context.Result = new UnauthorizedResult();
            return System.Threading.Tasks.Task.CompletedTask;
        }

        // ONLY on the accepted branch, and only after the check (#153-LTV-S1). A response that has
        // to carry this capability onward — the Live TV HLS playlist — reads it from here rather
        // than re-reading the query, so "this value was validated" is a fact the propagation path
        // depends on instead of an assumption it makes.
        //
        // #153-LTV-R1: a typed request FEATURE, not an HttpContext.Items entry. Retrieved by type
        // rather than by a key, scoped to this HttpContext, and gone when it is.
        context.HttpContext.Features.Set(new ValidatedPlaybackCapability(
            presented,
            validation.CapabilityId,
            itemId,
            mediaSourceId,
            validation.PlaySessionId,
            _scope,
            validation));

        return System.Threading.Tasks.Task.CompletedTask;
    }

    private static bool ContradictsDurableCredential(ClaimsPrincipal? user, Guid capabilityUserId)
    {
        if (user is null)
        {
            return false;
        }

        foreach (var identity in user.Identities)
        {
            if (identity.HasClaim(c => string.Equals(c.Type, InternalClaimTypes.PlaybackCapabilityId, StringComparison.Ordinal)))
            {
                continue;
            }

            if (identity.HasClaim(c => string.Equals(c.Type, InternalClaimTypes.IsApiKey, StringComparison.Ordinal)
                                       && bool.TryParse(c.Value, out var isApiKey) && isApiKey))
            {
                return true;
            }

            var durableUser = identity.FindFirst(InternalClaimTypes.UserId)?.Value;
            if (Guid.TryParse(durableUser, out var durableUserId) && !durableUserId.Equals(capabilityUserId))
            {
                return true;
            }
        }

        return false;
    }

    private static string? ReadString(AuthorizationFilterContext context, string? key)
    {
        if (key is null)
        {
            return null;
        }

        if (context.RouteData.Values.TryGetValue(key, out var routeValue) && routeValue is not null)
        {
            return Convert.ToString(routeValue, CultureInfo.InvariantCulture);
        }

        var queryValue = context.HttpContext.Request.Query[key].ToString();
        return string.IsNullOrEmpty(queryValue) ? null : queryValue;
    }

    private static Guid? ReadGuid(AuthorizationFilterContext context, string? key)
        => Guid.TryParse(ReadString(context, key), out var parsed) ? parsed : null;
}
