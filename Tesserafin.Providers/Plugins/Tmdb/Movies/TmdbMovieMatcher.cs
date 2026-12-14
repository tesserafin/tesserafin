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
    /// Finds the result whose title or original title equals the name, ignoring case, accents and punctuation.
    /// </summary>
    /// <remarks>
    /// TMDb's search by year also returns movies re-released that year, so a remake can come after its original.
    /// The release year closest to the expected one wins. A year off by one counts as equal, since a file's year
    /// is often the festival's, and TMDb's order then decides.
    /// </remarks>
    /// <param name="results">The search results, in TMDb's order.</param>
    /// <param name="name">The name searched for.</param>
    /// <param name="year">The expected release year, or 0 when unknown.</param>
    /// <returns>The matching result, or <c>null</c>.</returns>
    public static SearchMovie? FindByTitle(IReadOnlyList<SearchMovie>? results, string name, int year)
    {
        var key = GetKey(name);
        return key.Length == 0
            ? null
            : results?
                .Where(result => GetKey(result.Title) == key || GetKey(result.OriginalTitle) == key)
                .OrderBy(result => year > 0 ? Math.Max(GetYearDistance(result, year), 1) : 1)
                .FirstOrDefault();
    }

    /// <summary>
    /// Finds the result with an equal title released at most one year away from the given year.
    /// </summary>
    /// <param name="results">The search results, in TMDb's order.</param>
    /// <param name="name">The name searched for.</param>
    /// <param name="year">The expected release year.</param>
    /// <returns>The matching result, or <c>null</c>.</returns>
    public static SearchMovie? FindByTitleNearYear(IReadOnlyList<SearchMovie>? results, string name, int year)
    {
        var near = results?.Where(result => GetYearDistance(result, year) <= 1).ToList();
        return FindByTitle(near, name, year);
    }

    private static int GetYearDistance(SearchMovie result, int year)
        => result.ReleaseDate is { } releaseDate ? Math.Abs(releaseDate.Year - year) : int.MaxValue;

    private static string GetKey(string? title)
        => string.Concat((title ?? string.Empty).RemoveDiacritics().Where(char.IsLetterOrDigit)).ToUpperInvariant();
}
