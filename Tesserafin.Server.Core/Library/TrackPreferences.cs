using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Tesserafin.Controller.Collections;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Database.Implementations;
using Tesserafin.Model.Entities;
using Tesserafin.Model.Globalization;

namespace Tesserafin.Server.Core.Library;

/// <inheritdoc/>
public sealed class TrackPreferences(IDbContextFactory<TesserafinDbContext> factory, ILocalizationManager localization, Lazy<ICollectionManager> collections) : ITrackPreferences
{
    // Two first choices of the same kind would both add their line.
    private readonly Lock _writing = new();

    /// <inheritdoc/>
    public bool Set(User user, BaseItem item, MediaStreamType type, int? index, IReadOnlyList<MediaStream> streams)
    {
        var group = GroupOf(item);
        if (group.Equals(Guid.Empty) || type is not (MediaStreamType.Audio or MediaStreamType.Subtitle))
        {
            return false;
        }

        var subtitle = type == MediaStreamType.Subtitle;
        if (index.HasValue && !(subtitle ? user.RememberSubtitleSelections : user.RememberAudioSelections))
        {
            return false;
        }

        MediaStream? selected = null;
        if (index.HasValue && !(subtitle && index == -1))
        {
            selected = streams.FirstOrDefault(s => s.Type == type && s.Index == index && s.Index >= 0);
            if (string.IsNullOrWhiteSpace(selected?.Language) || string.Equals(selected.Language.Trim(), "und", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        lock (_writing)
        {
            Save(user.Id, group, subtitle, index.HasValue, selected);
        }

        return true;
    }

    private void Save(Guid userId, Guid group, bool subtitle, bool keep, MediaStream? selected)
    {
        using var db = factory.CreateDbContext();
        var preference = db.TrackPreferences.Find(userId, group, subtitle);
        if (!keep)
        {
            if (preference is not null)
            {
                db.TrackPreferences.Remove(preference);
                db.SaveChanges();
            }

            return;
        }

        if (preference is null)
        {
            preference = new TrackPreference { UserId = userId, GroupId = group, IsSubtitle = subtitle };
            db.TrackPreferences.Add(preference);
        }

        preference.Language = selected?.Language?.Trim();
        preference.Title = selected?.Title;
        preference.IsForced = selected?.IsForced ?? false;
        preference.IsHearingImpaired = selected?.IsHearingImpaired ?? false;
        db.SaveChanges();
    }

    /// <inheritdoc/>
    public (int? Audio, int? Subtitle) Resolve(User user, BaseItem item, IReadOnlyList<MediaStream> streams)
    {
        var subtitles = user.RememberSubtitleSelections && user.SubtitleMode != SubtitlePlaybackMode.None;
        if (!user.RememberAudioSelections && !subtitles)
        {
            return default;
        }

        var group = GroupOf(item);
        if (group.Equals(Guid.Empty))
        {
            return default;
        }

        using var db = factory.CreateDbContext();
        var choices = db.TrackPreferences.AsNoTracking().Where(p => p.UserId.Equals(user.Id) && p.GroupId.Equals(group));
        int? audio = null;
        int? subtitle = null;
        foreach (var choice in choices)
        {
            if (choice.IsSubtitle && subtitles)
            {
                subtitle = choice.Language is null ? -1 : Match(choice, MediaStreamType.Subtitle, streams);
            }
            else if (!choice.IsSubtitle && user.RememberAudioSelections)
            {
                audio = Match(choice, MediaStreamType.Audio, streams);
            }
        }

        return (audio, subtitle);
    }

    private Guid GroupOf(BaseItem item) => item switch
    {
        Episode episode => episode.SeriesId,
        Movie movie => collections.Value.GetSaga(movie)?.Id ?? Guid.Empty,
        _ => Guid.Empty
    };

    private int? Match(TrackPreference choice, MediaStreamType type, IReadOnlyList<MediaStream> streams)
    {
        var language = LanguageKey(choice.Language);
        return streams.Where(s => s.Type == type && s.Index >= 0
                && string.Equals(LanguageKey(s.Language), language, StringComparison.OrdinalIgnoreCase)
                && s.IsForced == choice.IsForced && s.IsHearingImpaired == choice.IsHearingImpaired)
            .OrderByDescending(s => !string.IsNullOrEmpty(choice.Title) && s.Title == choice.Title)
            .Select(s => (int?)s.Index)
            .FirstOrDefault();
    }

    // Match ISO 639 aliases (fr/fra/fre) without collapsing regional or script tags.
    // Keep the original value in storage so existing choices use the same lookup.
    private string? LanguageKey(string? language)
    {
        var code = language?.Trim();
        return code?.Length is 2 or 3 ? localization.FindLanguageInfo(code)?.Name ?? code : code;
    }
}
