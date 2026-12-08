using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Tesserafin.Api.Helpers;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Session;
using Tesserafin.Controller.Session.PlayOn;
using Tesserafin.Model.Session.PlayOn;

namespace Tesserafin.Api.Controllers;

/// <summary>
/// Play on: receiver registration and command admission (RFC-0009).
/// </summary>
[Route("PlayOn")]
[Authorize]
public class PlayOnController : BaseTesserafinApiController
{
    private readonly IPlayOnReceiverRegistry _registry;
    private readonly ISessionManager _sessionManager;
    private readonly IUserManager _userManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlayOnController"/> class.
    /// </summary>
    /// <param name="registry">The Play on receiver registry.</param>
    /// <param name="sessionManager">The session manager.</param>
    /// <param name="userManager">The user manager.</param>
    public PlayOnController(IPlayOnReceiverRegistry registry, ISessionManager sessionManager, IUserManager userManager)
    {
        _registry = registry;
        _sessionManager = sessionManager;
        _userManager = userManager;
    }

    /// <summary>
    /// Registers the calling session as a Play on receiver. Registering again replaces the previous reference.
    /// </summary>
    /// <response code="200">The receiver is registered.</response>
    /// <response code="409">The session does not accept media control: report capabilities with media control and connect its WebSocket first.</response>
    /// <returns>The new registration.</returns>
    [HttpPost("Receivers")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PlayOnReceiverDto>> RegisterReceiver()
    {
        var session = await RequestHelpers.GetSession(_sessionManager, _userManager, HttpContext).ConfigureAwait(false);
        var registration = _registry.Register(session);
        if (registration is null)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Not controllable",
                Detail = "This session does not accept media control. Report capabilities with media control and connect the session WebSocket first.",
            });
        }

        return registration;
    }

    /// <summary>
    /// Lists the receivers the caller may control.
    /// </summary>
    /// <response code="200">The receivers registered by the caller's user.</response>
    /// <returns>An <see cref="IReadOnlyList{PlayOnReceiverDto}"/> of controllable receivers.</returns>
    [HttpGet("Receivers")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PlayOnReceiverDto>>> GetReceivers()
    {
        var session = await RequestHelpers.GetSession(_sessionManager, _userManager, HttpContext).ConfigureAwait(false);
        return Ok(_registry.GetReceivers(session));
    }

    /// <summary>
    /// Reads a receiver's current state.
    /// </summary>
    /// <param name="reference">The receiver reference.</param>
    /// <response code="200">The receiver state.</response>
    /// <response code="403">The caller may not control this receiver.</response>
    /// <response code="404">The reference is unknown or was superseded.</response>
    /// <returns>A <see cref="PlayOnReceiverDto"/> with the current revision.</returns>
    [HttpGet("Receivers/{reference}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PlayOnReceiverDto>> GetReceiver([FromRoute, Required] string reference)
    {
        var session = await RequestHelpers.GetSession(_sessionManager, _userManager, HttpContext).ConfigureAwait(false);
        var result = _registry.GetReceiver(session, reference);
        return result.Outcome == PlayOnOutcome.Admitted ? result.Receiver! : ToFailure(result);
    }

    /// <summary>
    /// Sends a command to a receiver. The command is admitted only if the reference, the expected revision and the
    /// expected play session still match the receiver, checked atomically with authorization.
    /// </summary>
    /// <param name="reference">The receiver reference.</param>
    /// <param name="request">The command and the receiver state the caller last observed.</param>
    /// <response code="202">The command was admitted; the receiver's next state confirms its effect.</response>
    /// <response code="400">The command is missing a required argument.</response>
    /// <response code="403">The caller may not control this receiver. Nothing changed.</response>
    /// <response code="404">The reference is unknown or was superseded.</response>
    /// <response code="409">Stale: the revision or play session changed. The body is the current state.</response>
    /// <response code="422">The receiver does not declare this command.</response>
    /// <returns>The receiver state after admission.</returns>
    [HttpPost("Receivers/{reference}/Commands")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<PlayOnReceiverDto>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PlayOnReceiverDto>> SendCommand(
        [FromRoute, Required] string reference,
        [FromBody, Required] PlayOnCommandRequest request)
    {
        var session = await RequestHelpers.GetSession(_sessionManager, _userManager, HttpContext).ConfigureAwait(false);
        var result = _registry.TryAdmit(session, reference, request);
        return result.Outcome switch
        {
            PlayOnOutcome.Admitted => Accepted(result.Receiver),
            PlayOnOutcome.Stale => Conflict(result.Receiver),
            _ => ToFailure(result),
        };
    }

    private ObjectResult ToFailure(PlayOnResult result)
    {
        var (status, title, detail) = result.Outcome switch
        {
            PlayOnOutcome.Refused => (StatusCodes.Status403Forbidden, "Refused", "Only the receiver's own user may control it. Nothing changed."),
            PlayOnOutcome.Unsupported => (StatusCodes.Status422UnprocessableEntity, "Unsupported", "The receiver does not declare this command."),
            PlayOnOutcome.Invalid => (StatusCodes.Status400BadRequest, "Invalid command", "The command is missing a required argument or has one out of range."),
            _ => (StatusCodes.Status404NotFound, "Unknown receiver", "The receiver reference is unknown or was superseded."),
        };

        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail };
        problem.Extensions["reason"] = result.Outcome.ToString();
        return new ObjectResult(problem) { StatusCode = status };
    }
}
