using System;
using System.Linq;
using System.Net;
using System.Net.Mime;
using System.Threading.Tasks;
using System.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Extensions;
using Tesserafin.Common.Net;
using Tesserafin.Extensions;

namespace Tesserafin.Api.Middleware;

/// <summary>
/// Refuses the devices outside the home while access from outside is off, and those that come without HTTPS.
/// </summary>
public class OutsideAccessMiddleware
{
    private const string AccessIsOff = "This server answers its home network only. Its administrator can allow access from outside in the dashboard, under Networking.";
    private const string UnknownProxy = "This request came through a reverse proxy that this server does not know. Its administrator can write the address of the proxy in the dashboard, under Networking.";
    private const string NeedsHttps = "From outside the home, this server answers over HTTPS only.";

    private readonly RequestDelegate _next;
    private readonly ILogger<OutsideAccessMiddleware> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="OutsideAccessMiddleware"/> class.
    /// </summary>
    /// <param name="next">The next delegate in the pipeline.</param>
    /// <param name="logger">The logger to log to.</param>
    public OutsideAccessMiddleware(RequestDelegate next, ILogger<OutsideAccessMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    /// <summary>
    /// Executes the middleware action.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="networkManager">The network manager.</param>
    /// <param name="remoteAccess">Knows the address to use outside.</param>
    /// <returns>The async task.</returns>
    public Task Invoke(HttpContext httpContext, INetworkManager networkManager, IRemoteAccess remoteAccess)
    {
        if (IsFromOutsideThroughUnknownProxy(httpContext.Request, networkManager))
        {
            return RefuseAsync(httpContext, UnknownProxy);
        }

        // The first is the server itself.
        if (httpContext.IsLocal() || networkManager.IsInLocalNetwork(httpContext.GetNormalizedRemoteIP()))
        {
            return _next(httpContext);
        }

        if (!networkManager.IsAccessAllowed(httpContext.GetNormalizedRemoteIP()))
        {
            return RefuseAsync(httpContext, AccessIsOff);
        }

        var request = httpContext.Request;
        if (request.IsHttps)
        {
            return _next(httpContext);
        }

        // This address answers: the certificate authority reached the server there.
        if (remoteAccess.GetInfo().Address is { } address)
        {
            httpContext.Response.Redirect(
                new Uri(address).GetLeftPart(UriPartial.Authority) + request.PathBase + request.Path + request.QueryString,
                permanent: false,
                preserveMethod: true);
            return Task.CompletedTask;
        }

        return RefuseAsync(httpContext, NeedsHttps);
    }

    /// <summary>
    /// A proxy in the home hides its visitors, who would pass for devices of the home. The addresses given by a known
    /// proxy are read, and removed from this header, before this middleware. What is left there proves nothing, so it
    /// can take a right away but never give one.
    /// </summary>
    private static bool IsFromOutsideThroughUnknownProxy(HttpRequest request, INetworkManager networkManager)
        => request.Headers.GetCommaSeparatedValues("X-Forwarded-For").Any(
            x => IPEndPoint.TryParse(x, out var visitor) && !networkManager.IsInLocalNetwork(visitor.Address));

    private Task RefuseAsync(HttpContext httpContext, string reason)
    {
        _logger.LogWarning(
            "Refused a request to {Path} from {RemoteIP}. {Reason}",
            // url-encode to block log injection, then cross the shared logging boundary so the
            // guarantee does not rest on the encoder's own escaping rules
            HttpUtility.UrlEncode(httpContext.Request.Path).ToSingleLogLine(),
            httpContext.GetNormalizedRemoteIP(),
            reason);
        httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
        httpContext.Response.ContentType = MediaTypeNames.Text.Plain;
        return httpContext.Response.WriteAsync(reason, httpContext.RequestAborted);
    }
}
