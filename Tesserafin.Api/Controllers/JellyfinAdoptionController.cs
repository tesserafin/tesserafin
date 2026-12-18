using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Tesserafin.Api.Extensions;
using Tesserafin.Api.Models.AdoptionDtos;
using Tesserafin.Common.Api;
using Tesserafin.Controller.Adoption;
using Tesserafin.Model.Adoption;
using Tesserafin.Model.Querying;

namespace Tesserafin.Api.Controllers;

/// <summary>
/// Imports watch state from a Jellyfin server (RFC-0010). Administrators only.
/// </summary>
/// <remarks>
/// Capture, plan, apply, roll back and report. Only an apply or a rollback writes to accounts or
/// user data. Refusals return <c>400</c> or <c>409</c> with a fixed code in <c>detail</c>.
/// </remarks>
[Route("Adoption/Jellyfin/Sessions")]
[Authorize(Policy = Policies.RequiresElevation)]
[Tags("Adoption")]
public class JellyfinAdoptionController : BaseTesserafinApiController
{
    private readonly IJellyfinAdoptionService _adoptionService;

    /// <summary>
    /// Initializes a new instance of the <see cref="JellyfinAdoptionController"/> class.
    /// </summary>
    /// <param name="adoptionService">Instance of the <see cref="IJellyfinAdoptionService"/> interface.</param>
    public JellyfinAdoptionController(IJellyfinAdoptionService adoptionService)
    {
        _adoptionService = adoptionService;
    }

    /// <summary>
    /// Starts capturing a Jellyfin server.
    /// </summary>
    /// <param name="request">The server address and API key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="202">Capture started. Poll the session until it leaves <c>Capturing</c>.</response>
    /// <response code="400">The address or key is refused.</response>
    /// <response code="409">A capture is already running.</response>
    /// <returns>The new session.</returns>
    [HttpPost]
    [ProducesResponseType<AdoptionSessionDto>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdoptionSessionDto>> StartJellyfinImport(
        [FromBody, Required] StartJellyfinAdoptionRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var session = await _adoptionService.StartAsync(User.GetUserId(), request.ServerUrl, request.ApiKey, cancellationToken).ConfigureAwait(false);
            return AcceptedAtAction(nameof(GetJellyfinImportSession), new { sessionId = session.Id }, session);
        }
        catch (AdoptionRequestException ex)
        {
            return Refused(ex);
        }
    }

    /// <summary>
    /// Gets the import sessions, newest first.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">Sessions returned.</response>
    /// <returns>The sessions.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AdoptionSessionDto>>> GetJellyfinImportSessions(CancellationToken cancellationToken = default)
        => Ok(await _adoptionService.GetSessionsAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Gets one import session.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">Session returned.</response>
    /// <response code="404">Session not found.</response>
    /// <returns>The session.</returns>
    [HttpGet("{sessionId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdoptionSessionDto>> GetJellyfinImportSession(
        [FromRoute, Required] Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        var session = await _adoptionService.GetSessionAsync(sessionId, cancellationToken).ConfigureAwait(false);
        return session is null ? NotFound() : Ok(session);
    }

    /// <summary>
    /// Builds the plan from a confirmed mapping, replacing any earlier plan.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="mapping">The confirmed mapping.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">Plan built.</response>
    /// <response code="400">The mapping is refused.</response>
    /// <response code="404">Session not found.</response>
    /// <response code="409">The session is not captured.</response>
    /// <returns>The plan summary.</returns>
    [HttpPut("{sessionId}/Plan")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdoptionPlanDto>> BuildJellyfinImportPlan(
        [FromRoute, Required] Guid sessionId,
        [FromBody, Required] AdoptionMappingDto mapping,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return Ok(await _adoptionService.PlanAsync(sessionId, mapping, cancellationToken).ConfigureAwait(false));
        }
        catch (AdoptionSessionNotFoundException)
        {
            return NotFound();
        }
        catch (AdoptionRequestException ex)
        {
            return Refused(ex);
        }
    }

    /// <summary>
    /// Gets the plan summary.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">Plan summary returned.</response>
    /// <response code="404">Session not found, or it has no plan.</response>
    /// <returns>The plan summary.</returns>
    [HttpGet("{sessionId}/Plan")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdoptionPlanDto>> GetJellyfinImportPlan(
        [FromRoute, Required] Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var plan = await _adoptionService.GetPlanAsync(sessionId, cancellationToken).ConfigureAwait(false);
            return plan is null ? NotFound() : Ok(plan);
        }
        catch (AdoptionSessionNotFoundException)
        {
            return NotFound();
        }
    }

    /// <summary>
    /// Gets plan records, in plan order.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="sourceUserId">Only this Jellyfin account.</param>
    /// <param name="category">Only this category.</param>
    /// <param name="startIndex">The first record.</param>
    /// <param name="limit">The most records to return, at most 500.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">Records returned.</response>
    /// <response code="404">Session not found, or it has no plan.</response>
    /// <returns>The records.</returns>
    [HttpGet("{sessionId}/Plan/Records")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<QueryResult<AdoptionPlanRecordDto>>> GetJellyfinImportPlanRecords(
        [FromRoute, Required] Guid sessionId,
        [FromQuery] string? sourceUserId,
        [FromQuery] AdoptionRecordCategory? category,
        [FromQuery] int startIndex = 0,
        [FromQuery] int limit = 100,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var records = await _adoptionService.GetPlanRecordsAsync(sessionId, sourceUserId, category, startIndex, limit, cancellationToken).ConfigureAwait(false);
            return records is null ? NotFound() : Ok(records);
        }
        catch (AdoptionSessionNotFoundException)
        {
            return NotFound();
        }
    }

    /// <summary>
    /// Applies the reviewed plan in the background.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="request">The reviewed plan digest, and the password and libraries of each account to create.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="202">Apply started. Poll the session until it leaves <c>Applying</c>.</response>
    /// <response code="400">A new account is refused.</response>
    /// <response code="404">Session not found.</response>
    /// <response code="409">The plan changed, the session is not planned, or another import operation runs.</response>
    /// <returns>The session.</returns>
    [HttpPost("{sessionId}/Apply")]
    [ProducesResponseType<AdoptionSessionDto>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdoptionSessionDto>> ApplyJellyfinImport(
        [FromRoute, Required] Guid sessionId,
        [FromBody, Required] AdoptionApplyDto request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var session = await _adoptionService.ApplyAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
            return AcceptedAtAction(nameof(GetJellyfinImportSession), new { sessionId }, session);
        }
        catch (AdoptionSessionNotFoundException)
        {
            return NotFound();
        }
        catch (AdoptionRequestException ex)
        {
            return Refused(ex);
        }
    }

    /// <summary>
    /// Undoes an applied import in the background, from its journal.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="202">Rollback started. Poll the session until it leaves <c>RollingBack</c>.</response>
    /// <response code="404">Session not found.</response>
    /// <response code="409">The session was not applied, or another import operation runs.</response>
    /// <returns>The session.</returns>
    [HttpPost("{sessionId}/Rollback")]
    [ProducesResponseType<AdoptionSessionDto>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdoptionSessionDto>> RollbackJellyfinImport(
        [FromRoute, Required] Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var session = await _adoptionService.RollbackAsync(sessionId, cancellationToken).ConfigureAwait(false);
            return AcceptedAtAction(nameof(GetJellyfinImportSession), new { sessionId }, session);
        }
        catch (AdoptionSessionNotFoundException)
        {
            return NotFound();
        }
        catch (AdoptionRequestException ex)
        {
            return Refused(ex);
        }
    }

    /// <summary>
    /// Gets the final report of an applied import.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">Report returned.</response>
    /// <response code="404">Session not found, or not applied.</response>
    /// <returns>The report.</returns>
    [HttpGet("{sessionId}/Report")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdoptionReportDto>> GetJellyfinImportReport(
        [FromRoute, Required] Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var report = await _adoptionService.GetReportAsync(sessionId, cancellationToken).ConfigureAwait(false);
            return report is null ? NotFound() : Ok(report);
        }
        catch (AdoptionSessionNotFoundException)
        {
            return NotFound();
        }
    }

    /// <summary>
    /// Deletes an import session, stopping its capture if one runs.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="204">Session deleted.</response>
    /// <response code="404">Session not found.</response>
    /// <response code="409">The session holds changes a rollback has not undone.</response>
    /// <returns>No content.</returns>
    [HttpDelete("{sessionId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult> DeleteJellyfinImportSession(
        [FromRoute, Required] Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _adoptionService.DeleteSessionAsync(sessionId, cancellationToken).ConfigureAwait(false) ? NoContent() : NotFound();
        }
        catch (AdoptionRequestException ex)
        {
            return Refused(ex);
        }
    }

    private ObjectResult Refused(AdoptionRequestException ex)
        => Problem(detail: ex.Code, statusCode: ex.IsConflict ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest);
}
