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
/// Fetches titles and air dates for numbered episodes in their original broadcast order.
/// </summary>
/// <param name="client">The shared TVmaze client.</param>
public sealed class TvMazeEpisodeProvider(TvMazeClient client) : IRemoteMetadataProvider<Episode, EpisodeInfo>, ILibraryOptInMetadataProvider, IHasOrder
{
    /// <inheritdoc />
    public string Name => TvMazeClient.ProviderName;

    /// <inheritdoc />
    public int Order => 10;

    /// <inheritdoc />
    public async Task<MetadataResult<Episode>> GetMetadata(EpisodeInfo info, CancellationToken cancellationToken)
    {
        if (info.IsMissingEpisode
            || info.ParentIndexNumber is not > 0
            || info.IndexNumber is not > 0
            || (info.IndexNumberEnd.HasValue && info.IndexNumberEnd != info.IndexNumber)
            || (!string.IsNullOrEmpty(info.SeriesDisplayOrder) && !string.Equals(info.SeriesDisplayOrder, "originalAirDate", StringComparison.OrdinalIgnoreCase)))
        {
            return new MetadataResult<Episode>();
        }

        var ids = TvMazeShowIds.From(info.SeriesProviderIds);
        var showId = TvMazeShowIds.ParseNumber(ids.TvMaze);
        if (ids.TvMaze is null && ids.HasValue)
        {
            var show = await client.ResolveShowAsync(ids, cancellationToken).ConfigureAwait(false);
            showId = show is { Id: > 0 } ? show.Id : null;
        }

        if (!showId.HasValue)
        {
            return new MetadataResult<Episode>();
        }

        var catalog = await client.GetEpisodesAsync(showId.Value, cancellationToken).ConfigureAwait(false);
        var matches = catalog?.Where(episode =>
                episode.Season == info.ParentIndexNumber
                && episode.Number == info.IndexNumber
                && string.Equals(episode.Type, "regular", StringComparison.Ordinal))
            .Take(2)
            .ToArray();

        if (matches is not { Length: 1 }
            || matches[0].Id <= 0
            || string.IsNullOrWhiteSpace(matches[0].Name)
            || (info.TryGetProviderId(MetadataProvider.TvMaze, out var existingId) && TvMazeShowIds.ParseNumber(existingId) != matches[0].Id))
        {
            return new MetadataResult<Episode>();
        }

        var match = matches[0];
        var episode = new Episode
        {
            Name = match.Name!,
            IndexNumber = info.IndexNumber,
            ParentIndexNumber = info.ParentIndexNumber,
            PremiereDate = match.Airdate?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            ProductionYear = match.Airdate?.Year
        };
        episode.SetProviderId(MetadataProvider.TvMaze, match.Id.ToString(CultureInfo.InvariantCulture));
        return new MetadataResult<Episode> { Item = episode, HasMetadata = true, QueriedById = true };
    }

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(EpisodeInfo searchInfo, CancellationToken cancellationToken)
    {
        var metadata = await GetMetadata(searchInfo, cancellationToken).ConfigureAwait(false);
        if (!metadata.HasMetadata)
        {
            return [];
        }

        var episode = metadata.Item;
        return
        [
            new RemoteSearchResult
            {
                Name = episode.Name,
                IndexNumber = episode.IndexNumber,
                ParentIndexNumber = episode.ParentIndexNumber,
                PremiereDate = episode.PremiereDate,
                ProductionYear = episode.ProductionYear,
                ProviderIds = episode.ProviderIds,
                SearchProviderName = Name
            }
        ];
    }

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
        => throw new NotSupportedException("TVmaze does not provide artwork in this integration.");
}
