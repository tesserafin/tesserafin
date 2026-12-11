#pragma warning disable CS1591

using System;
using Tesserafin.Controller.Dto;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Data.Entities;
using Tesserafin.Model.Querying;

namespace Tesserafin.Controller.TV
{
    /// <summary>
    /// The TV Series manager.
    /// </summary>
    public interface ITVSeriesManager
    {
        /// <summary>
        /// Gets a bounded page in series playback order, starting at an optional visible episode.
        /// </summary>
        /// <param name="series">The visible series to play.</param>
        /// <param name="user">The viewer, if any.</param>
        /// <param name="options">The item fields to load.</param>
        /// <param name="startItemId">The inclusive episode anchor.</param>
        /// <param name="startIndex">The offset past the anchor.</param>
        /// <param name="limit">The maximum number of items.</param>
        /// <returns>The ordered page.</returns>
        QueryResult<BaseItem> GetPlaybackQueue(Series series, User? user, DtoOptions options, Guid? startItemId, int? startIndex, int limit);

        /// <summary>
        /// Gets the next up.
        /// </summary>
        /// <param name="query">The next up query.</param>
        /// <param name="options">The dto options.</param>
        /// <returns>The next up items.</returns>
        QueryResult<BaseItem> GetNextUp(NextUpQuery query, DtoOptions options);

        /// <summary>
        /// Gets the next up.
        /// </summary>
        /// <param name="request">The next up request.</param>
        /// <param name="parentsFolders">The list of parent folders.</param>
        /// <param name="options">The dto options.</param>
        /// <returns>The next up items.</returns>
        QueryResult<BaseItem> GetNextUp(NextUpQuery request, BaseItem[] parentsFolders, DtoOptions options);
    }
}
