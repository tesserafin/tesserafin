using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Model.Adoption;
using Tesserafin.Model.Querying;

namespace Tesserafin.Controller.Adoption;

/// <summary>
/// Imports watch state from a Jellyfin server (RFC-0010). This surface captures and plans; it
/// writes nothing to accounts or user data.
/// </summary>
public interface IJellyfinAdoptionService
{
    /// <summary>
    /// Starts a capture of a Jellyfin server. The API key is kept in memory for the capture only.
    /// </summary>
    /// <param name="administratorId">The administrator starting the import.</param>
    /// <param name="serverUrl">The Jellyfin server address.</param>
    /// <param name="apiKey">A Jellyfin administrator API key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The new session, in <see cref="AdoptionSessionState.Capturing"/>.</returns>
    /// <exception cref="AdoptionRequestException">The address or key is refused, or a capture is already running.</exception>
    Task<AdoptionSessionDto> StartAsync(Guid administratorId, string serverUrl, string apiKey, CancellationToken cancellationToken);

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
    /// <param name="sourceUserId">Only this Jellyfin account, when given.</param>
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
    /// Deletes a session, stopping its capture if one runs.
    /// </summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> when a session was deleted.</returns>
    Task<bool> DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken);
}
