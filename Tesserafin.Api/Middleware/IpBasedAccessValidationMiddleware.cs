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
/// Refuses the devices outside the home while access from outside is off.
/// </summary>
public class IPBasedAccessValidationMiddleware
{
    private const string Refusal = "This server answers its home network only. Its administrator can allow access from outside in the dashboard, under Networking.";

    private readonly RequestDelegate _next;
    private readonly ILogger<IPBasedAccessValidationMiddleware> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="IPBasedAccessValidationMiddleware"/> class.
    /// </summary>
    /// <param name="next">The next delegate in the pipeline.</param>
    /// <param name="logger">The logger to log to.</param>
    public IPBasedAccessValidationMiddleware(RequestDelegate next, ILogger<IPBasedAccessValidationMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    /// <summary>
    /// Executes the middleware action.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="networkManager">The network manager.</param>
    /// <returns>The async task.</returns>
    public async Task Invoke(HttpContext httpContext, INetworkManager networkManager)
    {
        if (httpContext.IsLocal())
        {
            // Accessing from the same machine as the server.
            await _next(httpContext).ConfigureAwait(false);
            return;
        }

        var remoteIP = httpContext.GetNormalizedRemoteIP();

        if (!networkManager.IsAccessAllowed(remoteIP))
        {
            _logger.LogWarning(
                "Blocking request to {Path} by {RemoteIP}: access from outside the home is off",
                // url-encode to block log injection, then cross the shared logging boundary so the
                // guarantee does not rest on the encoder's own escaping rules
                HttpUtility.UrlEncode(httpContext.Request.Path).ToSingleLogLine(),
                remoteIP);
            httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
            httpContext.Response.ContentType = MediaTypeNames.Text.Plain;
            await httpContext.Response.WriteAsync(Refusal, httpContext.RequestAborted).ConfigureAwait(false);
            return;
        }

        await _next(httpContext).ConfigureAwait(false);
    }
}
