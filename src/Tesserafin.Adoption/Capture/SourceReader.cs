using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Capture;

/// <summary>
/// A GET-only, bounded reader of one source server.
/// </summary>
/// <remarks>
/// Only the listed paths can be read. Every response is size-capped, redirects and proxies are refused
/// by the named client, and every failure is reduced to a fixed <see cref="AdoptionFailureReason"/>:
/// no exception message, URL or response body leaves this class.
/// </remarks>
internal sealed class SourceReader
{
    /// <summary>
    /// The largest JSON response accepted.
    /// </summary>
    public const int MaxResponseBytes = 32 * 1024 * 1024;

    /// <summary>
    /// The most requests one capture may send.
    /// </summary>
    public const int MaxRequests = 8192;

    private static readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly HttpClient _client;
    private readonly Uri _baseUri;
    private readonly KeyValuePair<string, string> _keyHeader;
    private readonly string _identityPath;
    private readonly string[] _paths;
    private int _requests;

    /// <summary>
    /// Initializes a new instance of the <see cref="SourceReader"/> class.
    /// </summary>
    /// <param name="client">The adoption named client.</param>
    /// <param name="baseUri">The validated server address.</param>
    /// <param name="keyHeader">The header that carries the validated key.</param>
    /// <param name="identityPath">The path that tells what the server is. The key is never sent to it.</param>
    /// <param name="paths">The other paths that can be read.</param>
    public SourceReader(HttpClient client, Uri baseUri, KeyValuePair<string, string> keyHeader, string identityPath, params string[] paths)
    {
        _client = client;
        _baseUri = baseUri;
        _keyHeader = keyHeader;
        _identityPath = identityPath;
        _paths = paths;
    }

    /// <summary>
    /// Reads one allow-listed JSON endpoint.
    /// </summary>
    /// <typeparam name="T">The expected shape.</typeparam>
    /// <param name="path">The endpoint path.</param>
    /// <param name="query">The query parameters.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The value.</returns>
    public async Task<T> GetAsync<T>(string path, IReadOnlyList<KeyValuePair<string, string>> query, CancellationToken cancellationToken)
        where T : class
    {
        using var body = new MemoryStream();
        await DownloadAsync(path, query, body, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
        try
        {
            return JsonSerializer.Deserialize<T>(body.GetBuffer().AsSpan(0, (int)body.Length), _jsonOptions)
                ?? throw new CaptureException(AdoptionFailureReason.InvalidResponse);
        }
        catch (JsonException)
        {
            throw new CaptureException(AdoptionFailureReason.InvalidResponse);
        }
    }

    /// <summary>
    /// Copies one allow-listed endpoint to a stream.
    /// </summary>
    /// <param name="path">The endpoint path.</param>
    /// <param name="query">The query parameters.</param>
    /// <param name="destination">Where the body goes.</param>
    /// <param name="maxBytes">The largest body accepted.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task DownloadAsync(string path, IReadOnlyList<KeyValuePair<string, string>> query, Stream destination, long maxBytes, CancellationToken cancellationToken)
    {
        var identity = string.Equals(path, _identityPath, StringComparison.Ordinal);
        if (!identity && !_paths.Contains(path, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Path is outside the read-only capture surface.");
        }

        if (++_requests > MaxRequests)
        {
            throw new CaptureException(AdoptionFailureReason.LimitExceeded);
        }

        var url = _baseUri.AbsoluteUri.TrimEnd('/') + path;
        if (query.Count > 0)
        {
            url += "?" + string.Join('&', query.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!identity)
        {
            // The identity and version are checked before the key is ever sent, so a server that
            // is not a supported source never receives it.
            request.Headers.TryAddWithoutValidation(_keyHeader.Key, _keyHeader.Value);
        }

        request.Headers.Accept.ParseAdd("application/json");

        try
        {
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                throw new CaptureException(AdoptionFailureReason.Redirected);
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new CaptureException(AdoptionFailureReason.Unauthorized);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new CaptureException(AdoptionFailureReason.InvalidResponse);
            }

            if (response.Content.Headers.ContentLength > maxBytes)
            {
                throw new CaptureException(AdoptionFailureReason.LimitExceeded);
            }

            var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (body.ConfigureAwait(false))
            {
                await body.CopyCappedAsync(destination, maxBytes, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or HttpIOException)
        {
            throw new CaptureException(AdoptionFailureReason.Unreachable);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The client timeout, not a caller cancellation.
            throw new CaptureException(AdoptionFailureReason.Unreachable);
        }
    }
}
