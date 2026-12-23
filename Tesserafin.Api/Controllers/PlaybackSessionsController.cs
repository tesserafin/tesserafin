using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Tesserafin.Api.Constants;
using Tesserafin.Api.Extensions;
using Tesserafin.Api.Helpers;
using Tesserafin.Api.Models.PlaybackSessionDtos;
using Tesserafin.Common.Extensions;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.LiveTv;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Net.PlaybackCredentials;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Extensions;
using Tesserafin.MediaEncoding.Playback;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Model.MediaInfo;
using Tesserafin.Playback.Decision;

namespace Tesserafin.Api.Controllers;

/// <summary>
/// The playback session protocol of the clients: create, replace and end a session, and learn where its
/// stream is. A session is planned here, and everything served for it afterwards follows that plan.
/// </summary>
[Route("Playback/Sessions")]
[Authorize]
[Tags("Playback")]
public class PlaybackSessionsController : BaseTesserafinApiController
{
    private readonly IPlaybackSessionPlanner _planner;
    private readonly IPlaybackSessionManager _playbackSessionManager;
    private readonly IItemAccessService _itemAccessService;
    private readonly IUserManager _userManager;
    private readonly IMediaSourceManager _mediaSourceManager;
    private readonly IRecordingsManager _recordingsManager;
    private readonly ITranscodeManager _transcodeManager;
    private readonly IPlaybackCredentialService _credentialService;
    private readonly ILogger<PlaybackSessionsController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaybackSessionsController"/> class.
    /// </summary>
    /// <param name="planner">Decides how a session plays its item.</param>
    /// <param name="playbackSessionManager">Instance of the <see cref="IPlaybackSessionManager"/> interface.</param>
    /// <param name="itemAccessService">Instance of the <see cref="IItemAccessService"/> interface: the item as the user may see it.</param>
    /// <param name="userManager">Instance of the <see cref="IUserManager"/> interface.</param>
    /// <param name="mediaSourceManager">Instance of the <see cref="IMediaSourceManager"/> interface.</param>
    /// <param name="recordingsManager">Tells a Live TV recording still being written from a library video.</param>
    /// <param name="transcodeManager">Ends the jobs of a session that is replaced or deleted.</param>
    /// <param name="credentialService">Revokes the capabilities of a session that is deleted.</param>
    /// <param name="logger">
    /// Carries the client's <c>PlaybackAttemptId</c> in its scope during each action, so that the lines of
    /// every request of one attempt can be joined.
    /// </param>
    public PlaybackSessionsController(
        IPlaybackSessionPlanner planner,
        IPlaybackSessionManager playbackSessionManager,
        IItemAccessService itemAccessService,
        IUserManager userManager,
        IMediaSourceManager mediaSourceManager,
        IRecordingsManager recordingsManager,
        ITranscodeManager transcodeManager,
        IPlaybackCredentialService credentialService,
        ILogger<PlaybackSessionsController> logger)
    {
        _planner = planner;
        _playbackSessionManager = playbackSessionManager;
        _itemAccessService = itemAccessService;
        _userManager = userManager;
        _mediaSourceManager = mediaSourceManager;
        _recordingsManager = recordingsManager;
        _transcodeManager = transcodeManager;
        _credentialService = credentialService;
        _logger = logger;
    }

    /// <summary>
    /// Saves an explicit track choice for the current viewer across a series.
    /// </summary>
    /// <param name="episodeId">The episode whose streams the viewer selected from.</param>
    /// <param name="type">Audio or Subtitle.</param>
    /// <param name="index">The stream index, -1 for subtitles off, or omitted to clear the choice.</param>
    /// <param name="preferences">The series preference store.</param>
    /// <returns>The result of saving the preference.</returns>
    [HttpPut("~/Playback/SeriesTrackPreferences/{episodeId}/{type}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult SetSeriesTrackPreference(
        [FromRoute] Guid episodeId,
        [FromRoute] MediaStreamType type,
        [FromQuery] int? index,
        [FromServices] ISeriesTrackPreferences preferences)
    {
        var viewerId = User.GetUserId();
        var user = viewerId.Equals(Guid.Empty) ? null : _userManager.GetUserById(viewerId);
        if (user is null || _itemAccessService.GetVisibleItemById<Episode>(episodeId, user) is not { EnableRememberingTrackSelections: true } episode)
        {
            return NotFound();
        }

        var streams = _mediaSourceManager.GetMediaStreams(episode.Id);
        return preferences.Set(user, episode.SeriesId, type, index, streams) ? NoContent() : BadRequest();
    }

    /// <summary>
    /// Creates (or, if <see cref="CreatePlaybackSessionRequest.PlaySessionId"/> matches an
    /// existing session, replaces) a playback session.
    /// </summary>
    /// <param name="request">The session to plan.</param>
    /// <response code="200">Session created.</response>
    /// <response code="400">The declared capabilities or constraints are invalid.</response>
    /// <response code="404">Item not found.</response>
    /// <response code="422">No viable playback plan exists for the given options.</response>
    /// <returns>The created session's stable decision projection.</returns>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PlaybackSessionResponse>> CreatePlaybackSession([FromBody] CreatePlaybackSessionRequest request)
    {
        PlaybackSessionRequestValidator.Validate(request);

        using var attemptScope = BeginAttemptScope(request.PlaybackAttemptId);

        var sessionRequest = await Resolve(request, request.PlaySessionId, null, HttpContext.RequestAborted).ConfigureAwait(false);
        var plan = _planner.Plan(sessionRequest, out var refusal);
        if (plan is null)
        {
            // The live stream opened for this request must not outlive it.
            if (sessionRequest.LiveStreamId is { } opened)
            {
                await _mediaSourceManager.CloseLiveStream(opened).ConfigureAwait(false);
            }

            return NoViablePlan(refusal);
        }

        var session = _playbackSessionManager.Create(sessionRequest, plan, request.PlaySessionId, request.PlaybackAttemptId);

        // A POST naming a play session that already has one replaces that session in place:
        // nothing of an earlier plan's job may be served for the new one.
        await StopJobsOf(session).ConfigureAwait(false);

        _logger.LogInformation(
            "Playback session {SessionId} created (method {PlayMethod}, attempt {PlaybackAttemptId}).",
            session.Id,
            session.Plan.Execution.Method,
            session.PlaybackAttemptId);

        return Ok(PlaybackSessionResponseMapper.Map(session));
    }

    /// <summary>
    /// Fully re-plans an existing session with a complete new set of options.
    /// </summary>
    /// <param name="id">The session to replace.</param>
    /// <param name="request">The complete new options to plan.</param>
    /// <response code="200">Session updated.</response>
    /// <response code="400">The declared capabilities or constraints are invalid.</response>
    /// <response code="403">The caller is neither the session's owner nor an administrator.</response>
    /// <response code="404">Item or session not found.</response>
    /// <response code="422">The session exists but re-planning it with these options produces no viable plan.</response>
    /// <returns>The updated session's stable decision projection.</returns>
    [HttpPut("{id}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PlaybackSessionResponse>> ReplacePlaybackSession([FromRoute] PlaybackSessionId id, [FromBody] ReplacePlaybackSessionRequest request)
    {
        PlaybackSessionRequestValidator.Validate(request);

        using var attemptScope = BeginAttemptScope(request.PlaybackAttemptId);

        // Checked against the stored session: the UserId of the body is the caller's to choose.
        var existing = _playbackSessionManager.Get(id);
        if (existing is null)
        {
            return NotFound();
        }

        if (!CallerMayUse(existing))
        {
            return Forbid();
        }

        // A session that still plays the same channel or recording is planned on the stream it
        // already holds: no second one is opened for the same playback.
        var held = existing.Request.ItemId.Equals(request.ItemId) ? existing.Request.LiveStreamId : null;
        var sessionRequest = await Resolve(request, existing.PlaySessionId, held, HttpContext.RequestAborted).ConfigureAwait(false);
        var plan = _planner.Plan(sessionRequest, out var refusal);
        var session = plan is null ? null : _playbackSessionManager.Replace(id, sessionRequest, plan, request.PlaybackAttemptId);
        if (session is null)
        {
            // Nothing was replaced, so a stream opened for this request has no session to hold it.
            if (sessionRequest.LiveStreamId is { } opened && !string.Equals(opened, held, StringComparison.Ordinal))
            {
                await _mediaSourceManager.CloseLiveStream(opened).ConfigureAwait(false);
            }

            // 422 says that the new options have no plan and the session plays on as it was; 404 that
            // the session ended meanwhile. A client changing tracks needs to tell the two apart.
            return plan is null ? NoViablePlan(refusal) : NotFound();
        }

        // The plan changed and the play session did not: the job writing the previous plan's output
        // must be gone before the new plan's playlist is read.
        await StopJobsOf(existing).ConfigureAwait(false);

        // The attempt id is the stored one: a PUT that omits the field does not forget it.
        _logger.LogInformation(
            "Playback session {SessionId} replaced (method {OldPlayMethod} -> {NewPlayMethod}, attempt {PlaybackAttemptId}).",
            session.Id,
            existing.Plan.Execution.Method,
            session.Plan.Execution.Method,
            session.PlaybackAttemptId);

        return Ok(PlaybackSessionResponseMapper.Map(session));
    }

    /// <summary>
    /// Removes a playback session.
    /// </summary>
    /// <param name="id">The session to remove.</param>
    /// <response code="204">Session removed.</response>
    /// <response code="403">The caller is neither the session's owner nor an administrator.</response>
    /// <response code="404">Session not found.</response>
    /// <returns>No content.</returns>
    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeletePlaybackSession([FromRoute] PlaybackSessionId id)
    {
        // The id is logged as Value.ToString("N"), the text of its ToString() spelled out: the log
        // analysis cannot see through the override of a value bound from the route.
        var session = _playbackSessionManager.Get(id);
        if (session is null)
        {
            _logger.LogInformation("Playback session {SessionId} delete requested, but the session was already gone.", id.Value.ToString("N"));
            return NotFound();
        }

        // DELETE has no body: the attempt id is the one the session recorded.
        using var attemptScope = BeginAttemptScope(session.PlaybackAttemptId);

        if (!CallerMayUse(session))
        {
            return Forbid();
        }

        if (!_playbackSessionManager.Delete(id))
        {
            // It ended between the two calls: expiry, a revoked device, another DELETE.
            _logger.LogInformation("Playback session {SessionId} delete requested, but the session was already gone.", id.Value.ToString("N"));
            return NotFound();
        }

        // Deleting the session is the client's stop, so it ends what the session started. Only its
        // owner's: another user can use the same play session id.
        if (!string.IsNullOrEmpty(session.PlaySessionId))
        {
            _credentialService.RevokePlaySession(session.PlaySessionId, session.Request.UserId, null);
        }

        await StopJobsOf(session).ConfigureAwait(false);

        _logger.LogInformation(
            "Playback session {SessionId} deleted (attempt {PlaybackAttemptId}).",
            id.Value.ToString("N"),
            session.PlaybackAttemptId.ToSingleLogLine());
        return NoContent();
    }

    /// <summary>
    /// Gets where to read the stream of a planned session. This decides nothing: the plan is the one the
    /// session was created or last replaced with.
    /// </summary>
    /// <param name="id">The session to resolve a stream URL for.</param>
    /// <param name="startTimeTicks">
    /// The position, in ticks, to start reading from. It belongs to this request, not to the session's plan.
    /// </param>
    /// <response code="200">Descriptor resolved.</response>
    /// <response code="403">The caller is neither the session's owner nor an administrator.</response>
    /// <response code="404">Session not found.</response>
    /// <response code="409">The session has no play session id. Replace it with a request that gives one.</response>
    /// <response code="422">The session has no plannable stream - nothing can be served for it.</response>
    /// <returns>The resolved stream descriptor.</returns>
    [HttpGet("{id}/Stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)] // Never answered: every session has a plan. The contract check refuses to drop a status.
    public ActionResult<PlaybackSessionStreamDescriptor> GetPlaybackSessionStream([FromRoute] PlaybackSessionId id, [FromQuery] long startTimeTicks = 0)
    {
        if (startTimeTicks < 0)
        {
            return BadRequest("startTimeTicks must be non-negative.");
        }

        var session = _playbackSessionManager.Get(id);
        if (session is null)
        {
            return NotFound();
        }

        using var attemptScope = BeginAttemptScope(session.PlaybackAttemptId);

        if (!CallerMayUse(session))
        {
            return Forbid();
        }

        // The media routes find the session's jobs by its play session id.
        if (string.IsNullOrEmpty(session.PlaySessionId))
        {
            return Conflict("Session has no PlaySessionId - PUT a replacement request supplying one before requesting a stream URL.");
        }

        // A caller without a token of its own has no business reading a descriptor. The token is not
        // used: no descriptor carries a credential.
        if (string.IsNullOrEmpty(User.GetToken()))
        {
            return Forbid();
        }

        return Ok(PlaybackSessionStreamMapper.Map(session));
    }

    /// <summary>
    /// Whether the caller may read, replace or end a session: its owner or an administrator.
    /// </summary>
    private bool CallerMayUse(PlaybackSession session)
        => User.IsInRole(UserRoles.Administrator) || session.Request.UserId.Equals(User.GetUserId());

    /// <summary>
    /// Stops the jobs of a session. Their output is named after the play session, not after the plan, so
    /// what a job wrote for one plan would be served for the next. Only the jobs of the session's owner:
    /// the client chooses the play session id, and another user can choose the same.
    /// </summary>
    private async Task StopJobsOf(PlaybackSession session)
    {
        if (string.IsNullOrEmpty(session.PlaySessionId))
        {
            return;
        }

        var ownerId = session.Request.UserId;
        await _transcodeManager.StopTranscodingJobs(session.PlaySessionId, job => ownerId.Equals(job.UserId)).ConfigureAwait(false);
    }

    /// <summary>
    /// The refusal of a request without a plan, with a reason the client can act on when there is one.
    /// </summary>
    private ObjectResult NoViablePlan(PlaybackSessionRefusal refusal)
    {
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status422UnprocessableEntity,
            Title = "No playable output",
            Detail = refusal switch
            {
                PlaybackSessionRefusal.NoSource => "The item has no media source to play, or not the one the request names.",
                PlaybackSessionRefusal.NotTheHeldLiveStream => "The source to plan is not the live stream this session holds.",
                PlaybackSessionRefusal.NoSessionProvider => "This server cannot read the item's source for a playback session.",
                PlaybackSessionRefusal.ToneMappingUnavailable => "The item is HDR and the client plays SDR only, but this server's FFmpeg cannot convert HDR to SDR.",
                PlaybackSessionRefusal.SubtitleDeliveryNotExecuted => "The selected subtitle can be delivered only inside the output, which this server does not produce for a playback session, and it can neither be sent beside the stream nor burnt in.",
                PlaybackSessionRefusal.HdrOutputNotExecuted => "The item is HDR in a form the client cannot play, and the client accepts neither SDR nor another output this server produces for a playback session.",
                PlaybackSessionRefusal.TranscodeTargetNotExecuted => "The only transcode the client allows encodes to a codec this server does not encode for a playback session.",
                _ => "No permitted delivery matches the declared capabilities. Declare a compatible output profile, or allow transcoding.",
            },
        };
        if (refusal != PlaybackSessionRefusal.None)
        {
            // A stable code a client can show its own message for.
            problem.Extensions["reason"] = refusal.ToString();
        }

        return UnprocessableEntity(problem);
    }

    /// <summary>
    /// Completes what the client asks for with what this server knows: the user, the item as this user
    /// sees it, and the sources it can be played from.
    /// </summary>
    /// <param name="request">What the client asks for.</param>
    /// <param name="playSessionId">The play session the request belongs to.</param>
    /// <param name="heldLiveStreamId">The live stream the session already holds for the item, if any.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    private async Task<PlaybackSessionRequest> Resolve(
        PlaybackPlanRequestBase request,
        string? playSessionId,
        string? heldLiveStreamId,
        CancellationToken cancellationToken)
    {
        var userId = RequestHelpers.GetUserId(User, request.UserId);
        var user = _userManager.GetUserById(userId) ?? throw new ResourceNotFoundException();
        var item = _itemAccessService.GetVisibleItemById<BaseItem>(request.ItemId, user) ?? throw new ResourceNotFoundException();

        // A channel and a recording still being written are planned on one stream, opened here and held
        // by the session until it ends. FFmpeg reads that stream through its provider, never through
        // the routes that serve it to clients: they ask for a credential it does not have.
        var liveSource = item switch
        {
            LiveTvChannel => await OpenChannel(request, item, user, playSessionId, heldLiveStreamId, cancellationToken).ConfigureAwait(false),
            Video { Path: { Length: > 0 } path } when _recordingsManager.GetActiveRecordingInfo(path) is { } recording
                => await HeldStream(heldLiveStreamId, cancellationToken).ConfigureAwait(false)
                    ?? await _mediaSourceManager.OpenRecordingStream(recording, item.Id.ToString("N", CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false),
            _ => null,
        };

        // Anything else than a video or a track (a folder, a book) has no source to plan on.
        IReadOnlyList<MediaSourceInfo> sources = liveSource is not null
            ? [liveSource]
            : item is Video or Audio
                ? await _mediaSourceManager.GetPlaybackMediaSources(item, user, true, true, cancellationToken).ConfigureAwait(false)
                : [];

        return new PlaybackSessionRequest(
            item.MediaType == MediaType.Audio ? MediaKind.Audio : MediaKind.Video,
            item.Id,
            userId,
            User.GetDeviceId(),
            sources,
            liveSource is null ? request.MediaSourceId : liveSource.Id,
            request.Capabilities,
            request.Constraints,
            liveSource?.LiveStreamId);
    }

    /// <summary>
    /// The live stream a session holds, when it is still open.
    /// </summary>
    private async Task<MediaSourceInfo?> HeldStream(string? liveStreamId, CancellationToken cancellationToken)
        => liveStreamId is null ? null : await _mediaSourceManager.GetLiveStream(liveStreamId, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// The channel's tuner stream: the one the session holds, or a new one opened from the source the
    /// request names, the first when it names none.
    /// </summary>
    private async Task<MediaSourceInfo> OpenChannel(
        PlaybackPlanRequestBase request,
        BaseItem channel,
        User user,
        string? playSessionId,
        string? heldLiveStreamId,
        CancellationToken cancellationToken)
    {
        if (await HeldStream(heldLiveStreamId, cancellationToken).ConfigureAwait(false) is { } held)
        {
            return held;
        }

        // Some clients send the channel's own id where the id of a media source goes.
        var named = string.IsNullOrEmpty(request.MediaSourceId)
            || (Guid.TryParse(request.MediaSourceId, out var namedId) && namedId.Equals(channel.Id))
                ? null
                : request.MediaSourceId;
        var sources = await _mediaSourceManager.GetPlaybackMediaSources(channel, user, true, true, cancellationToken).ConfigureAwait(false);
        var source = sources.FirstOrDefault(s => named is null || string.Equals(s.Id, named, StringComparison.Ordinal));
        if (source is not { RequiresOpening: true, OpenToken: { Length: > 0 } openToken })
        {
            throw new ResourceNotFoundException();
        }

        var opened = await _mediaSourceManager.OpenLiveStream(
            new LiveStreamRequest
            {
                OpenToken = openToken,
                UserId = user.Id,
                ItemId = channel.Id,
                PlaySessionId = playSessionId,
                StartTimeTicks = request.Constraints.StartTimeTicks,
                AudioStreamIndex = request.Constraints.PreferredAudioStreamIndex,
                SubtitleStreamIndex = request.Constraints.PreferredSubtitleStreamIndex,
                MaxStreamingBitrate = request.Constraints.MaxBitrate,
                EnableDirectPlay = request.Constraints.AllowDirectPlay,
                EnableDirectStream = request.Constraints.AllowDirectStream,
            },
            cancellationToken).ConfigureAwait(false);
        return opened.MediaSource;
    }

    /// <summary>
    /// Opens a log scope with the attempt id, when there is one. It nests in the scope of the request, so a
    /// line carries both: the attempt id is the same on a retry, the request id is not.
    /// </summary>
    private IDisposable? BeginAttemptScope(string? playbackAttemptId)
    {
        if (string.IsNullOrEmpty(playbackAttemptId))
        {
            return null;
        }

        return _logger.BeginScope(new Dictionary<string, object>(1)
        {
            [PlaybackAttemptIdValidator.LogPropertyName] = playbackAttemptId
        });
    }
}
