using System;
using System.Collections.Generic;
using System.Globalization;
using Tesserafin.Model.Entities;

namespace Tesserafin.Providers.Plugins.TvMaze;

internal readonly record struct TvMazeShowIds(string? TvMaze, string? Imdb, string? Tvdb)
{
    public bool HasValue => TvMaze is not null || Imdb is not null || Tvdb is not null;

    public static TvMazeShowIds From(Dictionary<string, string>? ids)
        => new(GetId(ids, MetadataProvider.TvMaze), GetId(ids, MetadataProvider.Imdb), GetId(ids, MetadataProvider.Tvdb));

    public static int? ParseNumber(string? id)
        => int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : null;

    public static string? ParseImdb(string? value)
    {
        var id = value?.Trim();
        if (id is not null && Uri.TryCreate(id, UriKind.Absolute, out var url))
        {
            if ((url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp)
                || (!string.Equals(url.Host, "www.imdb.com", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(url.Host, "imdb.com", StringComparison.OrdinalIgnoreCase))
                || !url.AbsolutePath.StartsWith("/title/", StringComparison.Ordinal))
            {
                return null;
            }

            id = url.AbsolutePath["/title/".Length..].TrimEnd('/');
        }

        return id is { Length: >= 9 and <= 16 }
            && id.StartsWith("tt", StringComparison.OrdinalIgnoreCase)
            && id.AsSpan(2).IndexOfAnyExceptInRange('0', '9') < 0
            ? id.ToLowerInvariant()
            : null;
    }

    private static string? GetId(Dictionary<string, string>? ids, MetadataProvider provider)
        => ids?.TryGetValue(provider.ToString(), out var id) == true && !string.IsNullOrWhiteSpace(id) ? id.Trim() : null;
}
