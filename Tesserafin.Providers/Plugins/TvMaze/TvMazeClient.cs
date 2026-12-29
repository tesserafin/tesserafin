using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using AsyncKeyedLock;
using Microsoft.Extensions.Caching.Memory;
using Tesserafin.Common.Net;

namespace Tesserafin.Providers.Plugins.TvMaze;

/// <summary>
/// Shared catalogue client for the public TVmaze API.
/// </summary>
/// <param name="clients">The HTTP client factory.</param>
/// <param name="cache">The server memory cache.</param>
/// <param name="clock">The server time provider.</param>
public sealed class TvMazeClient(IHttpClientFactory clients, IMemoryCache cache, TimeProvider clock) : IDisposable
{
    internal const string ProviderName = "TVmaze";
    private static readonly Uri Api = new("https://api.tvmaze.com/");
    private static readonly TimeSpan RequestInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);
    private readonly AsyncKeyedLocker<string> _cacheLocks = new();
    private readonly SemaphoreSlim _requestGate = new(1, 1);
    private DateTimeOffset _nextRequest;
    private DateTimeOffset _rateLimitedUntil;

    internal Task<TvMazeSearchResult[]?> SearchAsync(string name, CancellationToken cancellationToken)
        => GetAsync<TvMazeSearchResult[]>("search/shows?q=" + Uri.EscapeDataString(name), cancellationToken);

    internal Task<TvMazeShow?> GetShowAsync(int id, CancellationToken cancellationToken)
        => GetAsync<TvMazeShow>(ShowPath(id), cancellationToken);

    internal Task<TvMazeShow?> FindByImdbAsync(string id, CancellationToken cancellationToken)
        => GetAsync<TvMazeShow>("lookup/shows?imdb=" + Uri.EscapeDataString(id), cancellationToken);

    internal Task<TvMazeShow?> FindByTvdbAsync(int id, CancellationToken cancellationToken)
        => GetAsync<TvMazeShow>("lookup/shows?thetvdb=" + id.ToString(CultureInfo.InvariantCulture), cancellationToken);

    internal Task<TvMazeEpisode[]?> GetEpisodesAsync(int showId, CancellationToken cancellationToken)
        => GetAsync<TvMazeEpisode[]>(ShowPath(showId) + "/episodes", cancellationToken);

    internal async Task<TvMazeShow?> ResolveShowAsync(TvMazeShowIds ids, CancellationToken cancellationToken)
    {
        TvMazeShow? show;
        if (ids.TvMaze is not null)
        {
            var id = TvMazeShowIds.ParseNumber(ids.TvMaze);
            show = id.HasValue ? await GetShowAsync(id.Value, cancellationToken).ConfigureAwait(false) : null;
            if (show?.Id != id)
            {
                return null;
            }
        }
        else if (ids.Imdb is not null)
        {
            var imdb = TvMazeShowIds.ParseImdb(ids.Imdb);
            show = imdb is null ? null : await FindByImdbAsync(imdb, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(show?.Externals?.Imdb, imdb, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }
        else
        {
            var tvdb = TvMazeShowIds.ParseNumber(ids.Tvdb);
            show = tvdb.HasValue ? await FindByTvdbAsync(tvdb.Value, cancellationToken).ConfigureAwait(false) : null;
            if (show?.Externals?.TheTvdb != tvdb)
            {
                return null;
            }
        }

        // Existing cross-catalogue IDs may be missing upstream. A conflicting
        // known ID means that applying the match could identify a different show.
        if (ids.Imdb is not null && show?.Externals?.Imdb is { } existingImdb
            && !string.Equals(TvMazeShowIds.ParseImdb(ids.Imdb), existingImdb, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (ids.Tvdb is not null && show?.Externals?.TheTvdb is { } existingTvdb
            && TvMazeShowIds.ParseNumber(ids.Tvdb) != existingTvdb)
        {
            return null;
        }

        return show;
    }

    /// <summary>
    /// Downloads a poster. The posters are not on the server of the catalogue, whose limits do not apply to them.
    /// </summary>
    /// <param name="url">The address that the catalogue gave.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The answer, which the caller disposes.</returns>
    internal Task<HttpResponseMessage> GetImageAsync(string url, CancellationToken cancellationToken)
        => TvMazeImage.IsOfTheCatalogue(url)
            ? clients.CreateClient(NamedClient.Default).GetAsync(new Uri(url), HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            : throw new ArgumentException("Not a poster of TVmaze.", nameof(url));

    /// <inheritdoc />
    public void Dispose()
    {
        _cacheLocks.Dispose();
        _requestGate.Dispose();
    }

    private static string ShowPath(int id) => "shows/" + id.ToString(CultureInfo.InvariantCulture);

    private async Task<T?> GetAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        using (await _cacheLocks.LockAsync(path, cancellationToken).ConfigureAwait(false))
        {
            var key = (typeof(TvMazeClient), path);
            if (cache.TryGetValue(key, out T? cached))
            {
                return cached;
            }

            var result = await RequestAsync<T>(path, cancellationToken).ConfigureAwait(false);
            cache.Set(key, result, result is null ? TimeSpan.FromMinutes(5) : TimeSpan.FromHours(1));
            return result;
        }
    }

    private async Task<T?> RequestAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        await _requestGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = clock.GetUtcNow();
            if (now < _rateLimitedUntil)
            {
                throw new HttpRequestException("TVmaze catalogue is rate limited.", null, HttpStatusCode.TooManyRequests);
            }

            var delay = _nextRequest - now;
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, clock, cancellationToken).ConfigureAwait(false);
            }

            _nextRequest = clock.GetUtcNow() + RequestInterval;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RequestTimeout);
            using var client = clients.CreateClient(NamedClient.Default);
            using var response = await client.GetAsync(new Uri(Api, path), HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                now = clock.GetUtcNow();
                var retryAfter = response.Headers.RetryAfter;
                var retryAt = retryAfter?.Date ?? (now + (retryAfter?.Delta ?? TimeSpan.FromSeconds(10)));
                _rateLimitedUntil = retryAt > now ? retryAt : now + TimeSpan.FromSeconds(10);
            }

            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken: timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // A provider timeout is a recoverable metadata failure. The scanner
            // uses caller cancellation to stop the entire refresh.
            throw new HttpRequestException("TVmaze catalogue request timed out.", ex);
        }
        finally
        {
            _requestGate.Release();
        }
    }
}
