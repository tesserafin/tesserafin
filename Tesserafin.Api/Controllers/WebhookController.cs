using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Tesserafin.Api.Models.WebhookDtos;
using Tesserafin.Common.Api;
using Tesserafin.Controller.Webhooks;

namespace Tesserafin.Api.Controllers;

/// <summary>
/// The applications that are told what happens on the server.
/// </summary>
/// <param name="webhooks">The applications.</param>
[Route("Webhooks")]
[Tags("Webhooks")]
[Authorize(Policy = Policies.RequiresElevation)]
public class WebhookController(IWebhookManager webhooks) : BaseTesserafinApiController
{
    /// <summary>
    /// Gets the applications that are told what happens.
    /// </summary>
    /// <response code="200">The applications, without the keys that sign their messages.</response>
    /// <returns>The applications.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<WebhookInfo>>> GetWebhooks()
        => Ok(await webhooks.GetAllAsync().ConfigureAwait(false));

    /// <summary>
    /// Adds an application to tell what happens.
    /// </summary>
    /// <param name="request">The application.</param>
    /// <response code="200">Added. The key that signs its messages is in this answer only.</response>
    /// <response code="400">The address is not a web address.</response>
    /// <returns>The application, with its key.</returns>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<WebhookInfo>> CreateWebhook([FromBody, Required] CreateWebhookDto request)
    {
        // A name and a password in the address would be dropped without a word.
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps)
            || url.UserInfo.Length > 0)
        {
            return BadRequest("The address must start with http:// or https://, without a name or a password.");
        }

        return await webhooks.CreateAsync(request.Name, url).ConfigureAwait(false);
    }

    /// <summary>
    /// Stops telling an application what happens.
    /// </summary>
    /// <param name="id">The id of the application.</param>
    /// <response code="204">Removed.</response>
    /// <response code="404">There is no such application.</response>
    /// <returns>An empty answer.</returns>
    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeleteWebhook([FromRoute, Required] Guid id)
        => await webhooks.DeleteAsync(id).ConfigureAwait(false) ? NoContent() : NotFound();

    /// <summary>
    /// Sends an application a message that says nothing, to see whether it answers.
    /// </summary>
    /// <param name="id">The id of the application.</param>
    /// <response code="200">Sent. The answer says how it went.</response>
    /// <response code="404">There is no such application.</response>
    /// <returns>How it went.</returns>
    [HttpPost("{id}/Test")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WebhookDelivery>> TestWebhook([FromRoute, Required] Guid id)
        => await webhooks.TestAsync(id, HttpContext.RequestAborted).ConfigureAwait(false) is { } delivery ? delivery : NotFound();
}
