using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tesserafin.Common.Extensions;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.MediaSegments;
using Tesserafin.Controller.Persistence;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Database.Implementations;
using Tesserafin.Extensions;
using Tesserafin.Model.MediaSegments;

namespace Tesserafin.Server.Implementations.MediaSegments;

/// <summary>
/// Manages media segments retrieval and storage.
/// </summary>
/// <param name="dbProvider">EFCore Database factory.</param>
/// <param name="chapterRepository">The chapter repository.</param>
public class MediaSegmentManager(IDbContextFactory<TesserafinDbContext> dbProvider, IChapterRepository chapterRepository) : IMediaSegmentManager
{
    private const string ChapterProviderName = "Embedded intro chapters";

    /// <inheritdoc />
    public async Task<IReadOnlyList<MediaSegmentDto>> GetSegmentsAsync(BaseItem item, IEnumerable<MediaSegmentType>? types)
    {
        var db = await dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            var stored = await db.MediaSegments
                .Where(e => e.ItemId.Equals(item.Id))
                .AsNoTracking()
                .ToArrayAsync().ConfigureAwait(false);
            var segments = stored.Select(Map);

            // The file knows its own intro better than a comparison with the other episodes.
            if (GetChapterIntro(item) is { } intro)
            {
                segments = segments.Where(segment => segment.Type != MediaSegmentType.Intro).Append(intro);
            }

            var wanted = types?.ToArray();
            return segments
                .Where(segment => wanted is null || wanted.Contains(segment.Type))
                .OrderBy(segment => segment.StartTicks)
                .ToArray();
        }
    }

    /// <inheritdoc />
    public bool HasSegments(BaseItem item)
    {
        using var db = dbProvider.CreateDbContext();
        return db.MediaSegments.Any(e => e.ItemId.Equals(item.Id)) || GetChapterIntro(item) is not null;
    }

    /// <inheritdoc />
    public async Task SetDetectedIntroAsync(Guid itemId, (long Start, long End)? intro, CancellationToken cancellationToken)
    {
        var db = await dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            var stored = await db.MediaSegments
                .Where(e => e.ItemId.Equals(itemId) && e.Type == MediaSegmentType.Intro && e.Origin == MediaSegmentOrigin.Detected)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            if (intro is { } found)
            {
                if (stored is [var only] && only.StartTicks == found.Start && only.EndTicks == found.End)
                {
                    return;
                }

                db.MediaSegments.Add(new MediaSegment
                {
                    ItemId = itemId,
                    Type = MediaSegmentType.Intro,
                    Origin = MediaSegmentOrigin.Detected,
                    StartTicks = found.Start,
                    EndTicks = found.End
                });
            }

            db.MediaSegments.RemoveRange(stored);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task DeleteSegmentsAsync(Guid itemId, CancellationToken cancellationToken)
    {
        var db = await dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            await db.MediaSegments.Where(e => e.ItemId.Equals(itemId)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private MediaSegmentDto? GetChapterIntro(BaseItem item)
    {
        // An item-level segment can only describe one timeline.
        if (item is not Episode { IsFileProtocol: true, IsVirtualItem: false, IsStacked: false } episode
            || episode.LocalAlternateVersions.Length != 0
            || episode.LinkedAlternateVersions.Length != 0
            || episode.RunTimeTicks is not > 0)
        {
            return null;
        }

        // Use the current chapter snapshot, so refreshing the media also replaces its intro boundaries.
        var chapters = chapterRepository.GetChapters([episode.Id])[episode.Id].ToList();
        int introIndex = -1;
        for (int i = 0; i < chapters.Count; i++)
        {
            if (string.Equals(chapters[i].Name?.Trim(), "Intro", StringComparison.OrdinalIgnoreCase))
            {
                if (introIndex != -1)
                {
                    return null;
                }

                introIndex = i;
            }
        }

        if (introIndex < 0 || introIndex + 1 == chapters.Count)
        {
            return null;
        }

        var start = chapters[introIndex].StartPositionTicks;
        var end = chapters[introIndex + 1].StartPositionTicks;
        if (start < 0 || end <= start || end >= episode.RunTimeTicks)
        {
            return null;
        }

        return new MediaSegmentDto
        {
            Id = FormattableString.Invariant($"{ChapterProviderName}/{episode.Id:N}/{start}/{end}").GetMD5(),
            ItemId = episode.Id,
            Type = MediaSegmentType.Intro,
            StartTicks = start,
            EndTicks = end,
            Origin = MediaSegmentOrigin.Chapter,
        };
    }

    private static MediaSegmentDto Map(MediaSegment segment)
    {
        return new MediaSegmentDto()
        {
            Id = segment.Id,
            EndTicks = segment.EndTicks,
            ItemId = segment.ItemId,
            StartTicks = segment.StartTicks,
            Type = segment.Type,
            Origin = segment.Origin
        };
    }
}
