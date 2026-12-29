using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.MetadataProviders;

namespace Tesserafin.Providers.Plugins.Omdb
{
    /// <summary>
    /// Resolves the operator-supplied OMDb credential into a request URL.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Tesserafin ships no OMDb credential. The value that used to be compiled in here was an
    /// inherited upstream key embedded directly in the request URL's <c>apikey</c> query parameter,
    /// so it was removed rather than annotated; OMDb is now operator-configured only, through
    /// <see cref="OmdbSettings.ApiKey"/>.
    /// </para>
    /// <para>
    /// OMDb rejects an unauthenticated request, so there is no anonymous form of any call here.
    /// Callers must ask this type first and issue nothing when the answer is
    /// <see langword="false"/> — the unconfigured state is a normal state, not an error.
    /// </para>
    /// <para>
    /// Three provider classes share this seam (item, episode and image), each holding its own
    /// <see cref="OmdbProvider"/>, and each is instantiated once at startup. The diagnostic is
    /// therefore latched here and emitted once for the server rather than once per provider.
    /// </para>
    /// </remarks>
    public sealed class OmdbApi
    {
        /// <summary>
        /// The anonymous root of the OMDb API. This carries no credential: an authenticated request
        /// is this root with the operator's key supplied as the <c>apikey</c> query parameter.
        /// </summary>
        public const string ApiRoot = "https://www.omdbapi.com";

        private readonly IMetadataProviderSettings _settings;
        private int _unconfiguredWarningEmitted;

        /// <summary>
        /// Initializes a new instance of the <see cref="OmdbApi"/> class.
        /// </summary>
        /// <param name="settings">The settings of the metadata providers.</param>
        public OmdbApi(IMetadataProviderSettings settings)
        {
            _settings = settings;
        }

        /// <summary>
        /// Gets the settings in use.
        /// </summary>
        public OmdbSettings Settings => _settings.Current.Omdb;

        /// <summary>
        /// Gets a value indicating whether an operator has supplied an OMDb API key.
        /// </summary>
        /// <remarks>
        /// Blank and whitespace-only values count as missing: OMDb answers such a request with an
        /// error document rather than the expected payload, so treating them as configured would
        /// trade a clear "not configured" diagnostic for an opaque deserialisation failure.
        /// </remarks>
        public bool IsConfigured
            => !string.IsNullOrWhiteSpace(Settings.ApiKey);

        /// <summary>
        /// Builds a credential-bearing OMDb request URL from the operator's configuration.
        /// </summary>
        /// <param name="query">Query string appended to the request, without a leading separator.</param>
        /// <param name="logger">Logger used to emit the one-time unconfigured diagnostic.</param>
        /// <param name="url">
        /// When this method returns <see langword="true"/>, the request URL; otherwise
        /// <see langword="null"/>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when an operator-supplied key exists and a request may be issued;
        /// otherwise <see langword="false"/>, in which case the caller must issue no request.
        /// </returns>
        public bool TryGetRequestUrl(string? query, ILogger logger, [NotNullWhen(true)] out string? url)
        {
            ArgumentNullException.ThrowIfNull(logger);

            var apiKey = Settings.ApiKey;
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                WarnUnconfiguredOnce(logger);
                url = null;
                return false;
            }

            url = ApiRoot + "?apikey=" + Uri.EscapeDataString(apiKey.Trim());

            if (!string.IsNullOrWhiteSpace(query))
            {
                url += "&" + query;
            }

            return true;
        }

        private void WarnUnconfiguredOnce(ILogger logger)
        {
            if (Interlocked.Exchange(ref _unconfiguredWarningEmitted, 1) != 0)
            {
                return;
            }

            logger.LogWarning(
                "No OMDb API key is configured. OMDb metadata and images are unavailable until an administrator sets one. Other metadata providers are unaffected.");
        }
    }
}
