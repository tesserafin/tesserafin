using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.Entities;
using Tesserafin.Model.Providers;

namespace Tesserafin.Providers.Plugins.TvMaze;

/// <summary>
/// Identifies series and supplies their catalogue titles and premiere dates.
/// </summary>
/// <param name="client">The shared TVmaze client.</param>
public sealed class TvMazeSeriesProvider(TvMazeClient client) : IRemoteMetadataProvider<Series, SeriesInfo>, ILibraryOptInMetadataProvider, IHasOrder
{
    /// <inheritdoc />
    public string Name => TvMazeClient.ProviderName;

    /// <inheritdoc />
    public int Order => 10;

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(SeriesInfo searchInfo, CancellationToken cancellationToken)
    {
        var ids = TvMazeShowIds.From(searchInfo.ProviderIds);
        if (!ids.HasValue)
        {
            ids = ids with { Imdb = TvMazeShowIds.ParseImdb(searchInfo.Name) };
        }

        if (ids.HasValue)
        {
            var show = await client.ResolveShowAsync(ids, cancellationToken).ConfigureAwait(false);
            return IsUsable(show) ? [ToSearchResult(show!)] : [];
        }

        var shows = await SearchAsync(searchInfo.Name, cancellationToken).ConfigureAwait(false);
        return shows.OrderByDescending(show => searchInfo.Year.HasValue && show.Premiered?.Year == searchInfo.Year)
            .Select(ToSearchResult);
    }

    /// <inheritdoc />
    public async Task<MetadataResult<Series>> GetMetadata(SeriesInfo info, CancellationToken cancellationToken)
    {
        var ids = TvMazeShowIds.From(info.ProviderIds);
        TvMazeShow? show;
        if (ids.HasValue)
        {
            show = await client.ResolveShowAsync(ids, cancellationToken).ConfigureAwait(false);
        }
        else if (info.HasProviderId(MetadataProvider.Tmdb))
        {
            // TVmaze has no TMDb ID lookup. Preserve the existing identity until a
            // supported cross-reference or a manually selected TVmaze ID is present.
            return new MetadataResult<Series>();
        }
        else
        {
            var candidates = await SearchAsync(info.Name, cancellationToken).ConfigureAwait(false);
            var matches = candidates.Where(candidate =>
                    string.Equals(candidate.Name, info.Name?.Trim(), StringComparison.OrdinalIgnoreCase)
                    && (!info.Year.HasValue || candidate.Premiered?.Year == info.Year))
                .Take(2)
                .ToArray();
            show = matches.Length == 1 ? matches[0] : null;
        }

        if (!IsUsable(show))
        {
            return new MetadataResult<Series>();
        }

        var result = ToSearchResult(show!);
        var series = new Series
        {
            Name = result.Name!,
            PremiereDate = result.PremiereDate,
            ProductionYear = result.ProductionYear,
            ProviderIds = result.ProviderIds
        };
        return new MetadataResult<Series> { Item = series, HasMetadata = true, QueriedById = ids.HasValue };
    }

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
        => client.GetImageAsync(url, cancellationToken);

    private static bool IsUsable(TvMazeShow? show) => show is { Id: > 0 } && !string.IsNullOrWhiteSpace(show.Name);

    private static RemoteSearchResult ToSearchResult(TvMazeShow show)
    {
        var result = new RemoteSearchResult
        {
            Name = show.Name,
            PremiereDate = show.Premiered?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            ProductionYear = show.Premiered?.Year,
            SearchProviderName = TvMazeClient.ProviderName,
            ImageUrl = TvMazeImage.IsOfTheCatalogue(show.Image?.Medium) ? show.Image!.Medium : null
        };
        result.SetProviderId(MetadataProvider.TvMaze, show.Id.ToString(CultureInfo.InvariantCulture));
        result.TrySetProviderId(MetadataProvider.Imdb, TvMazeShowIds.ParseImdb(show.Externals?.Imdb));
        if (show.Externals?.TheTvdb is > 0)
        {
            result.SetProviderId(MetadataProvider.Tvdb, show.Externals.TheTvdb.Value.ToString(CultureInfo.InvariantCulture));
        }

        return result;
    }

    private async Task<IEnumerable<TvMazeShow>> SearchAsync(string? title, CancellationToken cancellationToken)
    {
        var name = title?.Trim();
        if (name is not { Length: > 0 and <= 200 } || name.Contains("://", StringComparison.Ordinal))
        {
            return [];
        }

        var hits = await client.SearchAsync(name, cancellationToken).ConfigureAwait(false);
        return hits?.Select(hit => hit.Show).Where(IsUsable).OfType<TvMazeShow>().DistinctBy(show => show.Id) ?? [];
    }
}
