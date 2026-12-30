using System.Net.Mime;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Tesserafin.Api.Attributes;
using Tesserafin.Api.Extensions;
using Tesserafin.Api.Models.ClientLogDtos;
using Tesserafin.Controller.ClientEvent;

namespace Tesserafin.Api.Controllers;

/// <summary>
/// Client log controller.
/// </summary>
[Authorize]
[Tags("System")]
public class ClientLogController : BaseTesserafinApiController
{
    private const int MaxDocumentSize = 1_000_000;
    private readonly IClientEventLogger _clientEventLogger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClientLogController"/> class.
    /// </summary>
    /// <param name="clientEventLogger">Instance of the <see cref="IClientEventLogger"/> interface.</param>
    public ClientLogController(
        IClientEventLogger clientEventLogger)
    {
        _clientEventLogger = clientEventLogger;
    }

    /// <summary>
    /// Upload a document.
    /// </summary>
    /// <response code="200">Document saved.</response>
    /// <response code="413">Upload size too large.</response>
    /// <returns>Create response.</returns>
    [HttpPost("Document")]
    [ProducesResponseType(typeof(ClientLogDocumentResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    [AcceptsFile(MediaTypeNames.Text.Plain)]
    [RequestSizeLimit(MaxDocumentSize)]
    public async Task<ActionResult<ClientLogDocumentResponseDto>> LogFile()
    {
        if (Request.ContentLength > MaxDocumentSize)
        {
            // Manually validate to return proper status code.
            return StatusCode(StatusCodes.Status413PayloadTooLarge, $"Payload must be less than {MaxDocumentSize:N0} bytes");
        }

        var (clientName, clientVersion) = GetRequestInformation();
        var fileName = await _clientEventLogger.WriteDocumentAsync(clientName, clientVersion, Request.Body)
            .ConfigureAwait(false);
        return Ok(new ClientLogDocumentResponseDto(fileName));
    }

    private (string ClientName, string ClientVersion) GetRequestInformation()
    {
        var clientName = HttpContext.User.GetClient() ?? "unknown-client";
        var clientVersion = HttpContext.User.GetIsApiKey()
            ? "apikey"
            : HttpContext.User.GetVersion() ?? "unknown-version";

        return (clientName, clientVersion);
    }
}
