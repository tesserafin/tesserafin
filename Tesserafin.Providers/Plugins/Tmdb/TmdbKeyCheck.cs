using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Common.Net;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.MetadataProviders;

namespace Tesserafin.Providers.Plugins.Tmdb;

/// <summary>
/// Asks TMDb whether it accepts an API key, with the smallest request that needs one.
/// </summary>
/// <param name="clients">Gives the HTTP client.</param>
public sealed class TmdbKeyCheck(IHttpClientFactory clients) : ITmdbKeyCheck
{
    private const string Address = "https://api.themoviedb.org/3/configuration?api_key=";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    /// <inheritdoc />
    public async Task<ProviderKeyState> CheckAsync(string? apiKey, CancellationToken cancellationToken)
    {
        var key = apiKey?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            return ProviderKeyState.Missing;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            using var client = clients.CreateClient(NamedClient.Default);
            using var response = await client.GetAsync(new Uri(Address + Uri.EscapeDataString(key)), HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            return response.StatusCode switch
            {
                HttpStatusCode.OK => ProviderKeyState.Accepted,
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ProviderKeyState.Refused,
                _ => ProviderKeyState.Unreachable
            };
        }
        catch (HttpRequestException)
        {
            return ProviderKeyState.Unreachable;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ProviderKeyState.Unreachable;
        }
    }
}
