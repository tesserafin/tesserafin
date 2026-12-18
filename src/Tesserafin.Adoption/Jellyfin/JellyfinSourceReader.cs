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

namespace Tesserafin.Adoption.Jellyfin;

/// <summary>
/// A GET-only, bounded reader of one Jellyfin server.
/// </summary>
/// <remarks>
/// Only four paths can be read. Every response is size-capped, redirects and proxies are refused
/// by the named client, and every failure is reduced to a fixed <see cref="AdoptionFailureReason"/>:
/// no exception message, URL or response body leaves this class.
/// </remarks>
internal sealed class JellyfinSourceReader
{
    /// <summary>
    /// The largest response body accepted.
    /// </summary>
    public const int MaxResponseBytes = 32 * 1024 * 1024;

    /// <summary>
    /// The most requests one capture may send.
    /// </summary>
    public const int MaxRequests = 8192;

    /// <summary>
    /// The unauthenticated identity endpoint.
    /// </summary>
    public const string PublicInfoPath = "/System/Info/Public";

    private static readonly HashSet<string> _allowedPaths = new(StringComparer.Ordinal)
    {
        PublicInfoPath, "/Users", "/Library/VirtualFolders", "/Items"
    };

    private static readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly HttpClient _client;
    private readonly Uri _baseUri;
    private readonly string _authorization;
    private int _requests;

    /// <summary>
    /// Initializes a new instance of the <see cref="JellyfinSourceReader"/> class.
    /// </summary>
    /// <param name="client">The adoption named client.</param>
    /// <param name="baseUri">The validated server address.</param>
    /// <param name="apiKey">The validated API key.</param>
    public JellyfinSourceReader(HttpClient client, Uri baseUri, string apiKey)
    {
        _client = client;
        _baseUri = baseUri;
        _authorization = JellyfinEndpointPolicy.AuthorizationHeader(apiKey);
    }

    /// <summary>
    /// Reads and decodes one JSON resource.
    /// </summary>
    /// <typeparam name="T">The response shape.</typeparam>
    /// <param name="path">One of the four allowed paths.</param>
    /// <param name="query">The query parameters.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The decoded response.</returns>
    /// <exception cref="JellyfinCaptureException">The read failed.</exception>
    public async Task<T> GetAsync<T>(string path, IReadOnlyList<KeyValuePair<string, string>> query, CancellationToken cancellationToken)
        where T : class
    {
        if (!_allowedPaths.Contains(path))
        {
            throw new InvalidOperationException("Path is outside the read-only capture surface.");
        }

        if (++_requests > MaxRequests)
        {
            throw new JellyfinCaptureException(AdoptionFailureReason.LimitExceeded);
        }

        var url = _baseUri.AbsoluteUri.TrimEnd('/') + path;
        if (query.Count > 0)
        {
            url += "?" + string.Join('&', query.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.Equals(path, PublicInfoPath, StringComparison.Ordinal))
        {
            // The identity and version are checked before the key is ever sent, so a server that
            // is not a supported Jellyfin never receives it.
            request.Headers.TryAddWithoutValidation("Authorization", _authorization);
        }

        request.Headers.Accept.ParseAdd("application/json");

        byte[] body;
        try
        {
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (status is >= 300 and < 400)
            {
                throw new JellyfinCaptureException(AdoptionFailureReason.Redirected);
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new JellyfinCaptureException(AdoptionFailureReason.Unauthorized);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new JellyfinCaptureException(AdoptionFailureReason.InvalidResponse);
            }

            if (response.Content.Headers.ContentLength > MaxResponseBytes)
            {
                throw new JellyfinCaptureException(AdoptionFailureReason.LimitExceeded);
            }

            body = await ReadCappedAsync(response.Content, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            throw new JellyfinCaptureException(AdoptionFailureReason.Unreachable);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The client timeout, not a caller cancellation.
            throw new JellyfinCaptureException(AdoptionFailureReason.Unreachable);
        }

        try
        {
            return JsonSerializer.Deserialize<T>(body, _jsonOptions)
                ?? throw new JellyfinCaptureException(AdoptionFailureReason.InvalidResponse);
        }
        catch (JsonException)
        {
            throw new JellyfinCaptureException(AdoptionFailureReason.InvalidResponse);
        }
    }

    private static async Task<byte[]> ReadCappedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaxResponseBytes)
                {
                    throw new JellyfinCaptureException(AdoptionFailureReason.LimitExceeded);
                }

                await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            return buffer.ToArray();
        }
    }
}
