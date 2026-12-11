using System;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.Extensions;
using TMDbLib.Objects.Search;

namespace Tesserafin.Providers.Plugins.Tmdb.Movies;

/// <summary>
/// Picks the TMDb search result whose title is the one searched for.
/// </summary>
internal static class TmdbMovieMatcher
{
    /// <summary>
    /// Finds the first result whose title or original title equals the name, ignoring case, accents and punctuation.
    /// </summary>
    /// <param name="results">The search results, in TMDb's order.</param>
    /// <param name="name">The name searched for.</param>
    /// <returns>The matching result, or <c>null</c>.</returns>
    public static SearchMovie? FindByTitle(IReadOnlyList<SearchMovie>? results, string name)
    {
        var key = GetKey(name);
        return key.Length == 0
            ? null
            : results?.FirstOrDefault(result => GetKey(result.Title) == key || GetKey(result.OriginalTitle) == key);
    }

    /// <summary>
    /// Finds the result with an equal title released at most one year away from the given year, the closest first.
    /// </summary>
    /// <param name="results">The search results, in TMDb's order.</param>
    /// <param name="name">The name searched for.</param>
    /// <param name="year">The expected release year.</param>
    /// <returns>The matching result, or <c>null</c>.</returns>
    public static SearchMovie? FindByTitleNearYear(IReadOnlyList<SearchMovie>? results, string name, int year)
    {
        var near = results?
            .Where(result => result.ReleaseDate is not null && Math.Abs(result.ReleaseDate.Value.Year - year) <= 1)
            .OrderBy(result => Math.Abs(result.ReleaseDate!.Value.Year - year))
            .ToList();
        return FindByTitle(near, name);
    }

    private static string GetKey(string? title)
        => string.Concat((title ?? string.Empty).RemoveDiacritics().Where(char.IsLetterOrDigit)).ToUpperInvariant();
}
