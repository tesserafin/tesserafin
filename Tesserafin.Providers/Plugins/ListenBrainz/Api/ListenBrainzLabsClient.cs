using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Net;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.MetadataProviders;
using Tesserafin.Providers.Plugins.ListenBrainz.Api.Models;

namespace Tesserafin.Providers.Plugins.ListenBrainz.Api;

/// <summary>
/// Client for the ListenBrainz Labs API.
/// </summary>
public class ListenBrainzLabsClient : IDisposable
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMetadataProviderSettings _settings;
    private readonly ILogger<ListenBrainzLabsClient> _logger;
    private readonly SemaphoreSlim _rateLimitLock = new(1, 1);

    private DateTime _lastRequestTime = DateTime.MinValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="ListenBrainzLabsClient"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="settings">The settings of the metadata providers.</param>
    /// <param name="logger">The logger.</param>
    public ListenBrainzLabsClient(
        IHttpClientFactory httpClientFactory,
        IMetadataProviderSettings settings,
        ILogger<ListenBrainzLabsClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _settings = settings;
        _logger = logger;
    }

    /// <summary>
    /// Gets similar artists for the given MusicBrainz artist ID.
    /// </summary>
    /// <param name="artistMbid">The MusicBrainz artist ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A list of similar artist MusicBrainz IDs ordered by similarity score.</returns>
    public async Task<IReadOnlyList<Guid>> GetSimilarArtistsAsync(
        Guid artistMbid,
        CancellationToken cancellationToken)
    {
        var settings = _settings.Current.ListenBrainz;
        var baseUrl = settings.LabsServer;
        var algorithm = settings.Algorithm.ToApiString();
        var rateLimit = baseUrl == ListenBrainzSettings.DefaultLabsServer ? Math.Max(1.0, settings.RateLimit) : settings.RateLimit;

        // Enforce rate limit
        await EnforceRateLimitAsync(rateLimit, cancellationToken).ConfigureAwait(false);

        var url = $"{baseUrl}/similar-artists/json?artist_mbids={artistMbid}&algorithm={algorithm}";

        _logger.LogDebug("Fetching similar artists from ListenBrainz Labs: {Url}", url);

        try
        {
            var httpClient = _httpClientFactory.CreateClient(NamedClient.Default);
            var response = await httpClient.GetFromJsonAsync<List<SimilarArtistData>>(url, cancellationToken).ConfigureAwait(false);

            if (response is null || response.Count == 0)
            {
                _logger.LogDebug("No similar artists found for {ArtistMbid}", artistMbid);
                return [];
            }

            var similarMbids = response
                .Where(a => !a.ArtistMbid.Equals(artistMbid)) // Exclude the source artist
                .OrderByDescending(a => a.Score)
                .Select(a => a.ArtistMbid)
                .ToList();

            _logger.LogDebug("Found {Count} similar artists for {ArtistMbid}", similarMbids.Count, artistMbid);

            return similarMbids;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Failed to fetch similar artists from ListenBrainz Labs for {ArtistMbid}", artistMbid);
            return [];
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases unmanaged and - optionally - managed resources.
    /// </summary>
    /// <param name="disposing"><c>true</c> to release both managed and unmanaged resources; <c>false</c> to release only unmanaged resources.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _rateLimitLock.Dispose();
        }
    }

    private async Task EnforceRateLimitAsync(double rateLimitSeconds, CancellationToken cancellationToken)
    {
        await _rateLimitLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var timeSinceLastRequest = DateTime.UtcNow - _lastRequestTime;
            var requiredDelay = TimeSpan.FromSeconds(rateLimitSeconds) - timeSinceLastRequest;

            if (requiredDelay > TimeSpan.Zero)
            {
                await Task.Delay(requiredDelay, cancellationToken).ConfigureAwait(false);
            }

            _lastRequestTime = DateTime.UtcNow;
        }
        finally
        {
            _rateLimitLock.Release();
        }
    }
}
