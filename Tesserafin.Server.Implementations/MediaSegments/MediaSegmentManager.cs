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
            var wanted = types?.ToArray();
            return Choose(item, stored)
                .Where(segment => wanted is null || wanted.Contains(segment.Type))
                .OrderBy(segment => segment.StartTicks)
                .ToArray();
        }
    }

    /// <inheritdoc />
    public bool HasSegments(BaseItem item)
    {
        using var db = dbProvider.CreateDbContext();
        return Choose(item, db.MediaSegments.Where(e => e.ItemId.Equals(item.Id)).AsNoTracking().ToArray()).Any();
    }

    /// <inheritdoc />
    public async Task SetSegmentAsync(Guid itemId, MediaSegmentType type, MediaSegmentOrigin origin, (long Start, long End)? times, CancellationToken cancellationToken)
    {
        var db = await dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            var stored = await db.MediaSegments
                .Where(e => e.ItemId.Equals(itemId) && e.Type == type && e.Origin == origin)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            if (times is { } known)
            {
                if (stored is [var only] && only.StartTicks == known.Start && only.EndTicks == known.End)
                {
                    return;
                }

                db.MediaSegments.Add(new MediaSegment
                {
                    ItemId = itemId,
                    Type = type,
                    Origin = origin,
                    StartTicks = known.Start,
                    EndTicks = known.End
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

    /// <summary>Keeps one segment of each type: the one whose origin knows best.</summary>
    private IEnumerable<MediaSegmentDto> Choose(BaseItem item, IEnumerable<MediaSegment> stored)
    {
        var known = stored.Select(Map);
        if (GetChapterIntro(item) is { } chapter)
        {
            known = known.Append(chapter);
        }

        return known
            .GroupBy(segment => segment.Type)
            .Select(segments => segments.MinBy(segment => segment.Origin switch
            {
                MediaSegmentOrigin.Manual => 0,
                MediaSegmentOrigin.Chapter => 1,
                _ => 2
            })!)
            .Where(segment => segment.EndTicks > segment.StartTicks);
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
