using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Tesserafin.Api.Extensions;
using Tesserafin.Api.Helpers;
using Tesserafin.Api.ModelBinders;
using Tesserafin.Controller.Collections;
using Tesserafin.Controller.Dto;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Extensions;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Querying;

namespace Tesserafin.Api.Controllers;

/// <summary>
/// Movies controller.
/// </summary>
[Authorize]
[Tags("Movie")]
public class MoviesController : BaseTesserafinApiController
{
    private readonly IUserManager _userManager;
    private readonly IDtoService _dtoService;
    private readonly ISimilarItemsManager _similarItemsManager;
    private readonly ICollectionManager _collectionManager;
    private readonly IItemAccessService _itemAccessService;

    /// <summary>
    /// Initializes a new instance of the <see cref="MoviesController"/> class.
    /// </summary>
    /// <param name="userManager">Instance of the <see cref="IUserManager"/> interface.</param>
    /// <param name="dtoService">Instance of the <see cref="IDtoService"/> interface.</param>
    /// <param name="similarItemsManager">Instance of the <see cref="ISimilarItemsManager"/> interface.</param>
    /// <param name="collectionManager">Instance of the <see cref="ICollectionManager"/> interface.</param>
    /// <param name="itemAccessService">Instance of the <see cref="IItemAccessService"/> interface.</param>
    public MoviesController(
        IUserManager userManager,
        IDtoService dtoService,
        ISimilarItemsManager similarItemsManager,
        ICollectionManager collectionManager,
        IItemAccessService itemAccessService)
    {
        _userManager = userManager;
        _dtoService = dtoService;
        _similarItemsManager = similarItemsManager;
        _collectionManager = collectionManager;
        _itemAccessService = itemAccessService;
    }

    /// <summary>
    /// Gets the saga of a film: the films before and after it, in order.
    /// </summary>
    /// <param name="itemId">The film.</param>
    /// <param name="fields">Optional. The fields to return.</param>
    /// <response code="200">Saga returned.</response>
    /// <response code="204">The film belongs to none, or the viewer has no other film of it.</response>
    /// <response code="404">Film not found.</response>
    /// <returns>The saga, with its films.</returns>
    [HttpGet("{itemId}/Saga")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<SagaDto> GetSaga(
        [FromRoute] Guid itemId,
        [FromQuery, ModelBinder(typeof(CommaDelimitedCollectionModelBinder))] ItemFields[] fields)
    {
        var viewerId = User.GetUserId();
        var user = viewerId.Equals(Guid.Empty) ? null : _userManager.GetUserById(viewerId);
        if (user is null || _itemAccessService.GetVisibleItemById<Movie>(itemId, user) is not { } movie)
        {
            return NotFound();
        }

        if (_collectionManager.GetSaga(movie) is not { } collection)
        {
            return NoContent();
        }

        var films = _collectionManager.GetFilms(user, collection);
        return films.Count < 2
            ? NoContent()
            : new SagaDto(collection.Name, _dtoService.GetBaseItemDtos(films, new DtoOptions { Fields = fields }, user));
    }

    /// <summary>
    /// Gets movie recommendations.
    /// </summary>
    /// <param name="userId">Optional. Filter by user id, and attach user data.</param>
    /// <param name="parentId">Specify this to localize the search to a specific item or folder. Omit to use the root.</param>
    /// <param name="fields">Optional. The fields to return.</param>
    /// <param name="categoryLimit">The max number of categories to return.</param>
    /// <param name="itemLimit">The max number of items to return per category.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">Movie recommendations returned.</response>
    /// <returns>The list of movie recommendations.</returns>
    [HttpGet("Recommendations")]
    public async Task<ActionResult<IEnumerable<RecommendationDto>>> GetMovieRecommendations(
        [FromQuery] Guid? userId,
        [FromQuery] Guid? parentId,
        [FromQuery, ModelBinder(typeof(CommaDelimitedCollectionModelBinder))] ItemFields[] fields,
        [FromQuery] int categoryLimit = 5,
        [FromQuery] int itemLimit = 8,
        CancellationToken cancellationToken = default)
    {
        userId = RequestHelpers.GetUserId(User, userId);
        var user = userId.IsNullOrEmpty()
            ? null
            : _userManager.GetUserById(userId.Value);
        var dtoOptions = new DtoOptions { Fields = fields };

        var recommendations = await _similarItemsManager
            .GetMovieRecommendationsAsync(user, parentId ?? Guid.Empty, categoryLimit, itemLimit, dtoOptions, cancellationToken)
            .ConfigureAwait(false);

        return Ok(recommendations.Select(r => new RecommendationDto
        {
            BaselineItemName = r.BaselineItemName,
            CategoryId = r.CategoryId,
            RecommendationType = r.RecommendationType,
            Items = _dtoService.GetBaseItemDtos(r.Items, dtoOptions, user)
        }));
    }
}
