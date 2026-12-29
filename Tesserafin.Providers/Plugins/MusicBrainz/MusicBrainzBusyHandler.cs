using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Tesserafin.Providers.Plugins.MusicBrainz;

/// <summary>
/// Sends a request again when MusicBrainz is busy. It refuses many requests at busy times and asks to come
/// back a second later; without another try, an album stays without information until the next refresh.
/// </summary>
/// <param name="clock">Times the wait.</param>
public sealed class MusicBrainzBusyHandler(TimeProvider clock) : DelegatingHandler
{
    /// <summary>
    /// The number of times one request is sent.
    /// </summary>
    internal const int MaxTries = 10;

    private static readonly TimeSpan _shortestWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _longestWait = TimeSpan.FromSeconds(10);

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        for (var tries = 1; tries < MaxTries; tries++)
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.ServiceUnavailable)
            {
                return response;
            }

            await Task.Delay(Release(response), clock, cancellationToken).ConfigureAwait(false);
        }

        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Frees the connection of a refusal and tells how long to wait: the site gives a number of seconds or a time.
    /// </summary>
    private TimeSpan Release(HttpResponseMessage refusal)
    {
        using (refusal)
        {
            var retryAfter = refusal.Headers.RetryAfter;
            var wait = retryAfter?.Delta ?? retryAfter?.Date - clock.GetUtcNow() ?? _shortestWait;
            return TimeSpan.FromSeconds(Math.Clamp(wait.TotalSeconds, _shortestWait.TotalSeconds, _longestWait.TotalSeconds));
        }
    }
}
