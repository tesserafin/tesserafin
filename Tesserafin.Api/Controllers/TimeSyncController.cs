using System;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Tesserafin.Model.SyncPlay;

namespace Tesserafin.Api.Controllers;

/// <summary>
/// The time sync controller.
/// </summary>
[Route("")]
[Tags("System")]
public class TimeSyncController : BaseTesserafinApiController
{
    /// <summary>
    /// Gets the current UTC time.
    /// </summary>
    /// <response code="200">Time returned.</response>
    /// <returns>An <see cref="UtcTimeResponse"/> to sync the client and server time.</returns>
    [HttpGet("GetUtcTime")]
    [Obsolete("Only SyncPlay used this clock; it is removed with SyncPlay (#129 step 6).")]
    [ProducesResponseType(statusCode: StatusCodes.Status200OK)]
    public ActionResult<UtcTimeResponse> GetUtcTime()
    {
        // Important to keep the following line at the beginning
        var requestReceptionTime = DateTime.UtcNow;

        // Important to keep the following line at the end
        var responseTransmissionTime = DateTime.UtcNow;

        // Implementing NTP on such a high level results in this useless
        // information being sent. On the other hand it enables future additions.
        return new UtcTimeResponse(requestReceptionTime, responseTransmissionTime);
    }
}
