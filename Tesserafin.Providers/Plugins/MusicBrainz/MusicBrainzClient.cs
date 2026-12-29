using System;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Threading;
using MetaBrainz.MusicBrainz;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Net;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.MetadataProviders;

namespace Tesserafin.Providers.Plugins.MusicBrainz;

/// <summary>
/// Asks the MusicBrainz server of the settings.
/// </summary>
public sealed class MusicBrainzClient : IDisposable
{
    private readonly IMetadataProviderSettings _settings;
    private readonly IHttpClientFactory _clients;
    private readonly ILogger<MusicBrainzClient> _logger;
    private readonly Lock _queryLock = new();
    private Query _query;

    /// <summary>
    /// Initializes a new instance of the <see cref="MusicBrainzClient"/> class.
    /// </summary>
    /// <param name="settings">The settings of the metadata providers.</param>
    /// <param name="clients">Gives the HTTP client.</param>
    /// <param name="logger">The logger.</param>
    public MusicBrainzClient(IMetadataProviderSettings settings, IHttpClientFactory clients, ILogger<MusicBrainzClient> logger)
    {
        _settings = settings;
        _clients = clients;
        _logger = logger;

        ApplySettings();
        _query = CreateQuery();
        _settings.Saved += OnSettingsSaved;
    }

    /// <summary>
    /// Gets the settings in use.
    /// </summary>
    public MusicBrainzSettings Settings => _settings.Current.MusicBrainz;

    /// <summary>
    /// Gets the client for the server of the settings.
    /// </summary>
    public Query Query
    {
        get
        {
            lock (_queryLock)
            {
                return _query;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _settings.Saved -= OnSettingsSaved;
        lock (_queryLock)
        {
            _query.Dispose();
        }
    }

    [SuppressMessage("IDisposableAnalyzers.Correctness", "IDISP003:Dispose previous before re-assigning", Justification = "Requests may still be running on the previous Query. It is left to the garbage collector.")]
    private void OnSettingsSaved(object? sender, EventArgs e)
    {
        ApplySettings();
        lock (_queryLock)
        {
            _query = CreateQuery();
        }
    }

    private Query CreateQuery()
    {
        var query = new Query();
        query.ConfigureClientCreation(() => _clients.CreateClient(NamedClient.MusicBrainz));
        return query;
    }

    private void ApplySettings()
    {
        var settings = Settings;
        var officialServer = new Uri(MusicBrainzSettings.DefaultServer);
        if (!Uri.TryCreate(settings.Server, UriKind.Absolute, out var server))
        {
            _logger.LogWarning("The address of the MusicBrainz server is not valid. The official server is used.");
            server = officialServer;
        }

        Query.DefaultServer = server.DnsSafeHost;
        Query.DefaultPort = server.Port;
        Query.DefaultUrlScheme = server.Scheme;
        Query.DelayBetweenRequests = server.DnsSafeHost == officialServer.DnsSafeHost ? Math.Max(1.0, settings.RateLimit) : settings.RateLimit;
    }
}
