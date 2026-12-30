using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Tesserafin.Api.Extensions;
using Tesserafin.Api.Models.MediaSegmentDtos;
using Tesserafin.Common.Api;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.MediaSegments;
using Tesserafin.Data.Enums;
using Tesserafin.Model.MediaSegments;
using Tesserafin.Model.Querying;

namespace Tesserafin.Api.Controllers;

/// <summary>
/// Media Segments api.
/// </summary>
[Authorize]
[Tags("MediaSegment")]
public class MediaSegmentsController : BaseTesserafinApiController
{
    private readonly IMediaSegmentManager _mediaSegmentManager;
    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="MediaSegmentsController"/> class.
    /// </summary>
    /// <param name="mediaSegmentManager">MediaSegments Manager.</param>
    /// <param name="libraryManager">The Library manager.</param>
    public MediaSegmentsController(IMediaSegmentManager mediaSegmentManager, ILibraryManager libraryManager)
    {
        _mediaSegmentManager = mediaSegmentManager;
        _libraryManager = libraryManager;
    }

    /// <summary>
    /// Gets all media segments based on an itemId.
    /// </summary>
    /// <param name="itemId">The ItemId.</param>
    /// <param name="includeSegmentTypes">Optional filter of requested segment types.</param>
    /// <returns>A list of media segment objects related to the requested itemId.</returns>
    [HttpGet("{itemId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<QueryResult<MediaSegmentDto>>> GetItemSegments(
        [FromRoute, Required] Guid itemId,
        [FromQuery] IEnumerable<MediaSegmentType>? includeSegmentTypes = null)
    {
        var item = _libraryManager.GetItemById<BaseItem>(itemId, User.GetUserId());
        if (item is null)
        {
            return NotFound();
        }

        var items = await _mediaSegmentManager.GetSegmentsAsync(item, includeSegmentTypes).ConfigureAwait(false);
        return Ok(new QueryResult<MediaSegmentDto>(items));
    }

    /// <summary>
    /// Says where the intro or the credits of an episode are, in place of what the file or the server says. It holds
    /// until the file changes.
    /// </summary>
    /// <param name="itemId">The id of the episode.</param>
    /// <param name="type">The intro (Intro) or the credits (Outro).</param>
    /// <param name="times">The boundaries. An end that is also the start says that there is none.</param>
    /// <response code="204">The boundaries are stored.</response>
    /// <response code="400">The boundaries are not in the episode, or the type is another one.</response>
    /// <response code="404">There is no such episode.</response>
    /// <returns>A <see cref="NoContentResult"/> on success.</returns>
    [HttpPut("{itemId}/{type}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<ActionResult> SetSegmentTimes(
        [FromRoute, Required] Guid itemId,
        [FromRoute, Required] MediaSegmentType type,
        [FromBody, Required] SegmentTimesDto times)
        => CorrectAsync(itemId, type, (times.StartTicks, times.EndTicks));

    /// <summary>
    /// Forgets what an administrator said about the intro or the credits of an episode: the file and the server
    /// decide again.
    /// </summary>
    /// <param name="itemId">The id of the episode.</param>
    /// <param name="type">The intro (Intro) or the credits (Outro).</param>
    /// <response code="204">It is forgotten.</response>
    /// <response code="400">The type is another one.</response>
    /// <response code="404">There is no such episode.</response>
    /// <returns>A <see cref="NoContentResult"/> on success.</returns>
    [HttpDelete("{itemId}/{type}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<ActionResult> ForgetSegmentTimes([FromRoute, Required] Guid itemId, [FromRoute, Required] MediaSegmentType type)
        => CorrectAsync(itemId, type, null);

    private async Task<ActionResult> CorrectAsync(Guid itemId, MediaSegmentType type, (long Start, long End)? times)
    {
        if (_libraryManager.GetItemById<Episode>(itemId, User.GetUserId()) is not { } episode)
        {
            return NotFound();
        }

        if (type is not (MediaSegmentType.Intro or MediaSegmentType.Outro))
        {
            return BadRequest("Only the intro and the credits can be corrected.");
        }

        if (times is { } known && (known.Start < 0 || known.End < known.Start || known.End > (episode.RunTimeTicks ?? long.MaxValue)))
        {
            return BadRequest("The times have to be in the episode.");
        }

        await _mediaSegmentManager.SetSegmentAsync(itemId, type, MediaSegmentOrigin.Manual, times, HttpContext.RequestAborted).ConfigureAwait(false);
        return NoContent();
    }
}
