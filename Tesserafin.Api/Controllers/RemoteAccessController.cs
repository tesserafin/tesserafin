using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Tesserafin.Common.Api;
using Tesserafin.Common.Net;
using Tesserafin.Model.Net;

namespace Tesserafin.Api.Controllers;

/// <summary>
/// The access from outside the home.
/// </summary>
[Route("System/RemoteAccess")]
[Authorize(Policy = Policies.RequiresElevation)]
public class RemoteAccessController : BaseTesserafinApiController
{
    private readonly IRemoteAccess _remoteAccess;

    /// <summary>
    /// Initializes a new instance of the <see cref="RemoteAccessController"/> class.
    /// </summary>
    /// <param name="remoteAccess">The access from outside the home.</param>
    public RemoteAccessController(IRemoteAccess remoteAccess)
    {
        _remoteAccess = remoteAccess;
    }

    /// <summary>
    /// Describes the access from outside the home: its address and its certificate.
    /// </summary>
    /// <response code="200">The description returned.</response>
    /// <returns>The description.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<RemoteAccessInfo> GetRemoteAccess()
        => _remoteAccess.GetInfo();

    /// <summary>
    /// Tries to get a certificate now, for example after a change in the router.
    /// </summary>
    /// <response code="204">The server tries again.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpPost("Retry")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public ActionResult RetryRemoteAccess()
    {
        _remoteAccess.Retry();
        return NoContent();
    }
}
