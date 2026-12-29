using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Common;
using Tesserafin.Common.Net;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Updates;

namespace Tesserafin.Server.Core.Updates;

/// <summary>
/// Reads the published versions on GitHub, once a day at most, and only when somebody asks.
/// </summary>
/// <param name="host">Tells the version of this server.</param>
/// <param name="configuration">Tells whether the check is on.</param>
/// <param name="clients">Gives the HTTP client.</param>
/// <param name="time">The clock.</param>
public sealed class UpdateCheck(IApplicationHost host, IServerConfigurationManager configuration, IHttpClientFactory clients, TimeProvider time)
    : IUpdateCheck, IDisposable
{
    private const string Releases = "https://api.github.com/repos/tesserafin/tesserafin/releases?per_page=30";
    private const string Notes = "https://github.com/tesserafin/tesserafin/releases/tag/";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private UpdateReport? _last;
    private DateTimeOffset _askAgain;

    /// <inheritdoc />
    public async Task<UpdateReport> CheckAsync(CancellationToken cancellationToken)
    {
        if (!configuration.Configuration.EnableUpdateCheck)
        {
            return new UpdateReport(UpdateState.Off);
        }

        await _oneAtATime.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_last is null || time.GetUtcNow() >= _askAgain)
            {
                _last = await AskAsync(cancellationToken).ConfigureAwait(false);
                _askAgain = time.GetUtcNow() + (_last.State == UpdateState.Unreachable ? TimeSpan.FromHours(1) : TimeSpan.FromDays(1));
            }

            return _last;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _oneAtATime.Dispose();

    private async Task<UpdateReport> AskAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            using var client = clients.CreateClient(NamedClient.Default);
            var releases = await client.GetFromJsonAsync<IReadOnlyList<Release>>(new Uri(Releases), timeout.Token).ConfigureAwait(false);
            return Newest(releases ?? []) is { } newest && newest > Three(host.ApplicationVersion)
                ? new UpdateReport(UpdateState.Available, newest.ToString(), Notes + "v" + newest)
                : new UpdateReport(UpdateState.Current);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            return new UpdateReport(UpdateState.Unreachable);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new UpdateReport(UpdateState.Unreachable);
        }
    }

    /// <summary>
    /// Finds the newest version for this server. Before 1.0 every version is a pre-release; after it, a
    /// pre-release is not for everybody.
    /// </summary>
    private Version? Newest(IReadOnlyList<Release> releases)
        => releases
            .Where(release => !release.Prerelease || host.ApplicationVersion.Major == 0)
            .Select(release => release.Tag is ['v', .. var number] && Version.TryParse(number, out var version) && version is { Build: >= 0, Revision: < 0 } ? version : null)
            .Max();

    private static Version Three(Version version) => new(version.Major, version.Minor, version.Build);

    private sealed record Release([property: JsonPropertyName("tag_name")] string? Tag, [property: JsonPropertyName("prerelease")] bool Prerelease);
}
