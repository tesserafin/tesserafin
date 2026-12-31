using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Model.Adoption;
using Tesserafin.Model.Querying;

namespace Tesserafin.Controller.Adoption;

/// <summary>
/// Imports watch state from a source server (RFC-0010): capture, plan, apply, roll back, report.
/// </summary>
public interface IAdoptionService
{
    /// <summary>
    /// Starts a capture of a source server. The API key is kept in memory for the capture only.
    /// </summary>
    /// <param name="administratorId">The administrator starting the import.</param>
    /// <param name="source">The kind of the source server.</param>
    /// <param name="serverUrl">The source server address.</param>
    /// <param name="apiKey">An administrator API key of Jellyfin, or the token of the owner of the Plex server.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The new session, in <see cref="AdoptionSessionState.Capturing"/>.</returns>
    /// <exception cref="AdoptionRequestException">The address or key is refused, or a capture is already running.</exception>
    Task<AdoptionSessionDto> StartAsync(Guid administratorId, AdoptionSource source, string serverUrl, string apiKey, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the sessions, newest first.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The sessions.</returns>
    Task<IReadOnlyList<AdoptionSessionDto>> GetSessionsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Gets one session.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The session, or <c>null</c>.</returns>
    Task<AdoptionSessionDto?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// Builds a plan from a confirmed mapping and the current Tesserafin state, replacing any earlier plan.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="mapping">The confirmed mapping.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The plan summary.</returns>
    /// <exception cref="AdoptionSessionNotFoundException">The session does not exist.</exception>
    /// <exception cref="AdoptionRequestException">The session is not captured, or the mapping is refused.</exception>
    Task<AdoptionPlanDto> PlanAsync(Guid sessionId, AdoptionMappingDto mapping, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the current plan summary.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The plan summary, or <c>null</c> when the session has no plan.</returns>
    /// <exception cref="AdoptionSessionNotFoundException">The session does not exist.</exception>
    Task<AdoptionPlanDto?> GetPlanAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// Gets plan records, in plan order.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="sourceUserId">Only this source account, when given.</param>
    /// <param name="category">Only this category, when given.</param>
    /// <param name="startIndex">The first record.</param>
    /// <param name="limit">The most records to return.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The records, or <c>null</c> when the session has no plan.</returns>
    /// <exception cref="AdoptionSessionNotFoundException">The session does not exist.</exception>
    Task<QueryResult<AdoptionPlanRecordDto>?> GetPlanRecordsAsync(
        Guid sessionId,
        string? sourceUserId,
        AdoptionRecordCategory? category,
        int startIndex,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>
    /// Deletes a session, stopping its capture if one runs. A session whose changes are not undone is kept.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> when a session was deleted.</returns>
    /// <exception cref="AdoptionRequestException">The session holds changes a rollback has not undone.</exception>
    Task<bool> DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// Applies the reviewed plan in the background: creates the new accounts, then writes each
    /// importable record whose Tesserafin state is still empty, journaling every record. Resumes an
    /// interrupted apply without writing anything twice.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="request">The reviewed plan digest and the new accounts' passwords and libraries.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The session, in <see cref="AdoptionSessionState.Applying"/>.</returns>
    /// <exception cref="AdoptionSessionNotFoundException">The session does not exist.</exception>
    /// <exception cref="AdoptionRequestException">The plan changed, the session is not planned, another operation runs, or a new account is refused.</exception>
    Task<AdoptionSessionDto> ApplyAsync(Guid sessionId, AdoptionApplyDto request, CancellationToken cancellationToken);

    /// <summary>
    /// Undoes an applied import in the background from its journal: each record is restored only if
    /// it still holds what the import wrote, and each created account is deleted only if never used.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The session, in <see cref="AdoptionSessionState.RollingBack"/>.</returns>
    /// <exception cref="AdoptionSessionNotFoundException">The session does not exist.</exception>
    /// <exception cref="AdoptionRequestException">The session was not applied, or another operation runs.</exception>
    Task<AdoptionSessionDto> RollbackAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the final report: per account, what was imported, ignored, in conflict and not matched,
    /// and what a rollback restored.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The report, or <c>null</c> before the session was applied.</returns>
    /// <exception cref="AdoptionSessionNotFoundException">The session does not exist.</exception>
    Task<AdoptionReportDto?> GetReportAsync(Guid sessionId, CancellationToken cancellationToken);
}
