#nullable disable

using System;
using System.Collections.Generic;
using System.Threading;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.Persistence;

/// <summary>
/// Provides methods for accessing MediaStreams.
/// </summary>
public interface IMediaStreamRepository
{
    /// <summary>
    /// Gets the media streams.
    /// </summary>
    /// <param name="filter">The query.</param>
    /// <returns>IEnumerable{MediaStream}.</returns>
    IReadOnlyList<MediaStream> GetMediaStreams(MediaStreamQuery filter);

    /// <summary>
    /// Finds which items have a stream of a type, in one read.
    /// </summary>
    /// <param name="itemIds">The item ids.</param>
    /// <param name="type">The type of the stream.</param>
    /// <returns>The ids of the items that have one.</returns>
    IReadOnlySet<Guid> GetItemsWithStream(IReadOnlyCollection<Guid> itemIds, MediaStreamType type);

    /// <summary>
    /// Gets all language codes of the provided stream type.
    /// </summary>
    /// <param name="mediaStreamType">The type of the media stream.</param>
    /// <returns>IEnumerable{string}.</returns>
    IReadOnlyList<string> GetMediaStreamLanguages(MediaStreamType mediaStreamType);

    /// <summary>
    /// Saves the media streams.
    /// </summary>
    /// <param name="id">The identifier.</param>
    /// <param name="streams">The streams.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    void SaveMediaStreams(Guid id, IReadOnlyList<MediaStream> streams, CancellationToken cancellationToken);
}
