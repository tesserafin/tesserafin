using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Tesserafin.Controller.Library;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Database.Implementations;
using Tesserafin.Model.Entities;
using Tesserafin.Model.Globalization;

namespace Tesserafin.Server.Core.Library;

/// <inheritdoc/>
public sealed class SeriesTrackPreferences(IDbContextFactory<TesserafinDbContext> factory, ILocalizationManager localization) : ISeriesTrackPreferences
{
    /// <inheritdoc/>
    public bool Set(User user, Guid seriesId, MediaStreamType type, int? index, IReadOnlyList<MediaStream> streams)
    {
        if (seriesId.Equals(Guid.Empty) || type is not (MediaStreamType.Audio or MediaStreamType.Subtitle))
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

        using var db = factory.CreateDbContext();
        var preference = db.SeriesTrackPreferences.Find(user.Id, seriesId, subtitle);
        if (!index.HasValue)
        {
            if (preference is not null)
            {
                db.SeriesTrackPreferences.Remove(preference);
                db.SaveChanges();
            }

            return true;
        }

        if (preference is null)
        {
            preference = new SeriesTrackPreference { UserId = user.Id, SeriesId = seriesId, IsSubtitle = subtitle };
            db.SeriesTrackPreferences.Add(preference);
        }

        preference.Language = selected?.Language?.Trim();
        preference.Title = selected?.Title;
        preference.IsForced = selected?.IsForced ?? false;
        preference.IsHearingImpaired = selected?.IsHearingImpaired ?? false;
        db.SaveChanges();
        return true;
    }

    /// <inheritdoc/>
    public (int? Audio, int? Subtitle) Resolve(User user, Guid seriesId, IReadOnlyList<MediaStream> streams)
    {
        var subtitles = user.RememberSubtitleSelections && user.SubtitleMode != SubtitlePlaybackMode.None;
        if (seriesId.Equals(Guid.Empty) || (!user.RememberAudioSelections && !subtitles))
        {
            return default;
        }

        using var db = factory.CreateDbContext();
        var choices = db.SeriesTrackPreferences.AsNoTracking().Where(p => p.UserId.Equals(user.Id) && p.SeriesId.Equals(seriesId));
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

    private int? Match(SeriesTrackPreference choice, MediaStreamType type, IReadOnlyList<MediaStream> streams)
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
