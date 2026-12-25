using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.Persistence;

/// <summary>
/// Interface IChapterRepository.
/// </summary>
public interface IChapterRepository
{
    /// <summary>
    /// Deletes the chapters.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Task.</returns>
    Task DeleteChaptersAsync(Guid itemId, CancellationToken cancellationToken);

    /// <summary>
    /// Saves the chapters.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="chapters">The set of chapters.</param>
    void SaveChapters(Guid itemId, IReadOnlyList<ChapterInfo> chapters);

    /// <summary>
    /// Gets the chapters of some items, in one read.
    /// </summary>
    /// <param name="itemIds">The item ids.</param>
    /// <returns>The chapters of each item, in the order of their start.</returns>
    ILookup<Guid, ChapterInfo> GetChapters(IReadOnlyCollection<Guid> itemIds);

    /// <summary>
    /// Gets a single chapter of a BaseItem on a specific index.
    /// </summary>
    /// <param name="baseItemId">The BaseItems id.</param>
    /// <param name="index">The index of that chapter.</param>
    /// <returns>A chapter instance.</returns>
    ChapterInfo? GetChapter(Guid baseItemId, int index);
}
