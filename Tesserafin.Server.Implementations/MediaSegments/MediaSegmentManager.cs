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
    private static readonly (MediaSegmentType Type, string[] Names)[] _chapterNames =
    [
        (MediaSegmentType.Intro, ["Intro"]),
        (MediaSegmentType.Outro, ["Credits", "End Credits", "Outro"]),
    ];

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
        return stored
            .Select(Map)
            .Concat(GetChapterSegments(item))
            .GroupBy(segment => segment.Type)
            .Select(segments => segments.MinBy(segment => segment.Origin switch
            {
                MediaSegmentOrigin.Manual => 0,
                MediaSegmentOrigin.Chapter => 1,
                _ => 2
            })!)
            .Where(segment => segment.EndTicks > segment.StartTicks);
    }

    private IEnumerable<MediaSegmentDto> GetChapterSegments(BaseItem item)
    {
        // An item-level segment can only describe one timeline.
        if (item is not Episode { IsFileProtocol: true, IsVirtualItem: false, IsStacked: false, RunTimeTicks: { } length and > 0 } episode
            || episode.LocalAlternateVersions.Length != 0
            || episode.LinkedAlternateVersions.Length != 0)
        {
            yield break;
        }

        // Use the current chapter snapshot, so refreshing the media also replaces the boundaries.
        var chapters = chapterRepository.GetChapters([episode.Id])[episode.Id].ToList();
        foreach (var (type, names) in _chapterNames)
        {
            var named = chapters.FindAll(chapter => names.Contains(chapter.Name?.Trim(), StringComparer.OrdinalIgnoreCase));
            if (named is not [var only])
            {
                continue;
            }

            // Only the credits can be the last chapter: an intro is before something.
            var next = chapters.IndexOf(only) + 1;
            var start = only.StartPositionTicks;
            var end = next < chapters.Count ? chapters[next].StartPositionTicks : length;
            if (start < 0 || end <= start || end > length || (type == MediaSegmentType.Intro && end == length))
            {
                continue;
            }

            yield return new MediaSegmentDto
            {
                Id = FormattableString.Invariant($"Embedded chapters/{episode.Id:N}/{type}/{start}/{end}").GetMD5(),
                ItemId = episode.Id,
                Type = type,
                StartTicks = start,
                EndTicks = end,
                Origin = MediaSegmentOrigin.Chapter,
            };
        }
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
