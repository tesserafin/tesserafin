using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Model.MediaSegments;

namespace Tesserafin.Controller.MediaSegments;

/// <summary>
/// Knows the segments of the media: their intro, their credits and so on.
/// </summary>
public interface IMediaSegmentManager
{
    /// <summary>
    /// Gets the segments of an item.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="types">The types to include, or null for all of them.</param>
    /// <returns>The segments, in the order of the media.</returns>
    Task<IReadOnlyList<MediaSegmentDto>> GetSegmentsAsync(BaseItem item, IEnumerable<MediaSegmentType>? types);

    /// <summary>
    /// Checks whether an item has segments.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>True if there are segments for the item.</returns>
    /// TODO: this should be async but as the only caller BaseItem.GetVersionInfo isn't async, this is also not. Venson.
    bool HasSegments(BaseItem item);

    /// <summary>
    /// Replaces a segment that is known in one way, and leaves what is known in another. What an administrator says
    /// comes first, then the chapter of the file, then what the server found.
    /// </summary>
    /// <param name="itemId">The id of the item.</param>
    /// <param name="type">What it is: an item has one segment of a type at most.</param>
    /// <param name="origin">How it is known.</param>
    /// <param name="times">
    /// The boundaries in ticks, or null to forget them. An end that is also the start says that there is none.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that ends when it is stored.</returns>
    Task SetSegmentAsync(Guid itemId, MediaSegmentType type, MediaSegmentOrigin origin, (long Start, long End)? times, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes all segments of an item.
    /// </summary>
    /// <param name="itemId">The id of the item.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that ends when they are gone.</returns>
    Task DeleteSegmentsAsync(Guid itemId, CancellationToken cancellationToken);
}
