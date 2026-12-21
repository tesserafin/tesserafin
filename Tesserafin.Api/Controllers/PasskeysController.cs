using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Tesserafin.Api.Extensions;
using Tesserafin.Common.Api;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Passkeys;
using Tesserafin.Extensions;
using Tesserafin.Model.Passkeys;

namespace Tesserafin.Api.Controllers;

/// <summary>
/// Passkeys (RFC-0012): a person registers and manages their own; an administrator lists and revokes anyone's.
/// </summary>
[Route("Users")]
[Tags("Passkeys")]
public class PasskeysController : BaseTesserafinApiController
{
    private readonly IPasskeyManager _passkeys;
    private readonly IUserManager _users;

    /// <summary>Initializes a new instance of the <see cref="PasskeysController"/> class.</summary>
    /// <param name="passkeys">The passkey manager.</param>
    /// <param name="users">The user manager.</param>
    public PasskeysController(IPasskeyManager passkeys, IUserManager users)
    {
        _passkeys = passkeys;
        _users = users;
    }

    /// <summary>Starts registering a passkey for the signed-in person.</summary>
    /// <response code="200">Creation options for <c>navigator.credentials.create</c>.</response>
    /// <response code="400">The token is not a person's.</response>
    /// <response code="404">Passkeys are not enabled.</response>
    /// <returns>The ceremony.</returns>
    [HttpPost("Me/Passkeys/RegistrationOptions")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<PasskeyCeremony> GetPasskeyRegistrationOptions()
    {
        if (CurrentUserId() is not { } userId)
        {
            return BadRequest();
        }

        return _passkeys.BeginRegistration(userId);
    }

    /// <summary>Verifies and stores the signed-in person's new passkey.</summary>
    /// <param name="request">The browser's answer to the ceremony.</param>
    /// <param name="cancellationToken">Cancels the verification.</param>
    /// <response code="200">The stored passkey.</response>
    /// <response code="400">The ceremony expired or was used, or the credential does not verify.</response>
    /// <response code="404">Passkeys are not enabled.</response>
    /// <returns>The passkey.</returns>
    [HttpPost("Me/Passkeys")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PasskeyDto>> RegisterPasskey([FromBody, Required] RegisterPasskeyRequest request, CancellationToken cancellationToken)
    {
        if (CurrentUserId() is not { } userId)
        {
            return BadRequest();
        }

        return await _passkeys.CompleteRegistrationAsync(userId, request.CeremonyId, request.Credential, request.Name, User.GetDevice(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Lists the signed-in person's passkeys.</summary>
    /// <response code="200">The passkeys, newest first.</response>
    /// <response code="400">The token is not a person's.</response>
    /// <returns>The passkeys.</returns>
    [HttpGet("Me/Passkeys")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<IReadOnlyList<PasskeyDto>> GetMyPasskeys()
        => CurrentUserId() is { } userId ? Ok(_passkeys.GetPasskeys(userId)) : BadRequest();

    /// <summary>Renames one of the signed-in person's passkeys.</summary>
    /// <param name="passkeyId">The passkey to rename.</param>
    /// <param name="request">The new name.</param>
    /// <response code="200">Renamed.</response>
    /// <response code="404">No such passkey for this person.</response>
    /// <returns>The passkey with its new name.</returns>
    [HttpPatch("Me/Passkeys/{passkeyId}")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<PasskeyDto> RenameMyPasskey([FromRoute, Required] Guid passkeyId, [FromBody, Required] RenamePasskeyRequest request)
        => CurrentUserId() is { } userId ? _passkeys.Rename(userId, passkeyId, request.Name) : BadRequest();

    /// <summary>Deletes one of the signed-in person's passkeys.</summary>
    /// <param name="passkeyId">The passkey.</param>
    /// <response code="204">Deleted.</response>
    /// <response code="404">No such passkey for this person.</response>
    /// <returns>No content.</returns>
    [HttpDelete("Me/Passkeys/{passkeyId}")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult DeleteMyPasskey([FromRoute, Required] Guid passkeyId)
    {
        if (CurrentUserId() is not { } userId)
        {
            return BadRequest();
        }

        _passkeys.Delete(userId, passkeyId);
        return NoContent();
    }

    /// <summary>Lists a person's passkeys, for an administrator.</summary>
    /// <param name="userId">The person.</param>
    /// <response code="200">The passkeys, newest first.</response>
    /// <response code="404">Unknown user.</response>
    /// <returns>The passkeys.</returns>
    [HttpGet("{userId}/Passkeys")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<IReadOnlyList<PasskeyDto>> GetUserPasskeys([FromRoute, Required] Guid userId)
        => _users.GetUserById(userId) is null ? NotFound() : Ok(_passkeys.GetPasskeys(userId));

    /// <summary>Revokes one of a person's passkeys, for an administrator.</summary>
    /// <param name="userId">The person.</param>
    /// <param name="passkeyId">The passkey.</param>
    /// <response code="204">Revoked.</response>
    /// <response code="404">Unknown user or passkey.</response>
    /// <returns>No content.</returns>
    [HttpDelete("{userId}/Passkeys/{passkeyId}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult RevokeUserPasskey([FromRoute, Required] Guid userId, [FromRoute, Required] Guid passkeyId)
    {
        _passkeys.Delete(userId, passkeyId);
        return NoContent();
    }

    /// <summary>Revokes all of a person's passkeys, for an administrator, for example after a lost phone.</summary>
    /// <param name="userId">The person.</param>
    /// <response code="204">Revoked.</response>
    /// <response code="404">Unknown user.</response>
    /// <returns>No content.</returns>
    [HttpDelete("{userId}/Passkeys")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult RevokeAllUserPasskeys([FromRoute, Required] Guid userId)
    {
        if (_users.GetUserById(userId) is null)
        {
            return NotFound();
        }

        _passkeys.DeleteAll(userId);
        return NoContent();
    }

    private Guid? CurrentUserId()
    {
        var userId = User.GetUserId();
        return userId.IsEmpty() || _users.GetUserById(userId) is null ? null : userId;
    }
}
