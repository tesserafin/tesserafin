using System;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.Controller.Entities;
using Tesserafin.Model.Entities;
using Tesserafin.Model.Globalization;

namespace Tesserafin.Controller.Library;

/// <summary>
/// Scores an item's parental rating and keeps the values derived from it: the inherited rating
/// stored for parental filtering, and a container's rating taken from its children.
/// </summary>
public static class ItemParentalRating
{
    /// <summary>
    /// Gets the score of the item's effective rating: its own or inherited custom rating, else its
    /// own or inherited official rating, in its preferred metadata country.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="localization">Scores the rating.</param>
    /// <returns>The score; <c>null</c> when the item has no rating or the rating is unknown.</returns>
    public static ParentalRatingScore? GetScore(BaseItem item, ILocalizationManager localization)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(localization);

        var rating = item.CustomRatingForComparison;

        if (string.IsNullOrEmpty(rating))
        {
            rating = item.OfficialRatingForComparison;
        }

        if (string.IsNullOrEmpty(rating))
        {
            return null;
        }

        return localization.GetRatingScore(rating, item.GetPreferredMetadataCountryCode());
    }

    /// <summary>
    /// Stores the score of the item's effective rating as its inherited parental rating, or clears it
    /// when the item has no scored rating.
    /// </summary>
    /// <param name="item">The item whose metadata changed.</param>
    /// <param name="localization">Scores the rating.</param>
    /// <returns><see cref="ItemUpdateType.MetadataImport"/> when a stored value changed; otherwise <see cref="ItemUpdateType.None"/>.</returns>
    public static ItemUpdateType ApplyInherited(BaseItem item, ILocalizationManager localization)
    {
        var updateType = ItemUpdateType.None;

        var rating = GetScore(item, localization);
        if (rating is not null)
        {
            if (rating.Score != item.InheritedParentalRatingValue)
            {
                item.InheritedParentalRatingValue = rating.Score;
                updateType |= ItemUpdateType.MetadataImport;
            }

            if (rating.SubScore != item.InheritedParentalRatingSubValue)
            {
                item.InheritedParentalRatingSubValue = rating.SubScore;
                updateType |= ItemUpdateType.MetadataImport;
            }
        }
        else if (item.InheritedParentalRatingValue is not null)
        {
            item.InheritedParentalRatingValue = null;
            item.InheritedParentalRatingSubValue = null;
            updateType |= ItemUpdateType.MetadataImport;
        }

        return updateType;
    }

    /// <summary>
    /// Sets a container's official rating to the lowest-scored rating among its children; unknown
    /// ratings sort last, and a container whose children have no rating keeps its own.
    /// </summary>
    /// <param name="item">The container.</param>
    /// <param name="children">Its media children.</param>
    /// <param name="localization">Scores the ratings.</param>
    /// <returns><c>true</c> if the rating changed; otherwise <c>false</c>.</returns>
    public static bool UpdateFromChildren(BaseItem item, IReadOnlyList<BaseItem> children, ILocalizationManager localization)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(children);
        ArgumentNullException.ThrowIfNull(localization);

        var currentOfficialRating = item.OfficialRating;

        var ratings = children
            .Select(i => i.OfficialRating)
            .Where(i => !string.IsNullOrEmpty(i))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(rating => (Rating: rating, Score: localization.GetRatingScore(rating, item.GetPreferredMetadataCountryCode())))
            .OrderBy(i => i.Score is null ? 1001 : i.Score.Score)
            .ThenBy(i => i.Score is null ? 1001 : i.Score.SubScore)
            .Select(i => i.Rating);

        item.OfficialRating = ratings.FirstOrDefault() ?? currentOfficialRating;

        return !string.Equals(
            currentOfficialRating ?? string.Empty,
            item.OfficialRating ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);
    }
}
