using System;
using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace Tesserafin.Controller.Extensions
{
    /// <summary>
    /// Configuration extensions for <c>Tesserafin.Controller</c>.
    /// </summary>
    public static class ConfigurationExtensions
    {
        /// <summary>
        /// The key for a setting that specifies the default redirect path
        /// to use for requests where the URL base prefix is invalid or missing..
        /// </summary>
        public const string DefaultRedirectKey = "DefaultRedirectPath";

        /// <summary>
        /// The key for the address override option.
        /// </summary>
        public const string AddressOverrideKey = "PublishedServerUrl";

        /// <summary>
        /// The key that decides, over the setting of the dashboard, whether the home network can find the server.
        /// </summary>
        public const string AutoDiscoveryKey = "AutoDiscovery";

        /// <summary>
        /// The key for the address of the certificate authority, for a test authority or one of a company.
        /// </summary>
        public const string CertificateAuthorityKey = "CertificateAuthority";

        /// <summary>
        /// The key for a setting that indicates whether the application should host web client content.
        /// </summary>
        public const string HostWebClientKey = "hostwebclient";

        /// <summary>
        /// The key for the FFmpeg probe size option.
        /// </summary>
        public const string FfmpegProbeSizeKey = "FFmpeg:probesize";

        /// <summary>
        /// The key for the skipping FFmpeg validation.
        /// </summary>
        public const string FfmpegSkipValidationKey = "FFmpeg:novalidation";

        /// <summary>
        /// The key for the FFmpeg analyze duration option.
        /// </summary>
        public const string FfmpegAnalyzeDurationKey = "FFmpeg:analyzeduration";

        /// <summary>
        /// The key for the FFmpeg image extraction performance tradeoff option.
        /// </summary>
        public const string FfmpegImgExtractPerfTradeoffKey = "FFmpeg:imgExtractPerfTradeoff";

        /// <summary>
        /// The key for the FFmpeg path option.
        /// </summary>
        public const string FfmpegPathKey = "ffmpeg";

        /// <summary>
        /// The key for a setting that indicates whether kestrel should bind to a unix socket.
        /// </summary>
        public const string BindToUnixSocketKey = "kestrel:socket";

        /// <summary>
        /// The key for the unix socket path.
        /// </summary>
        public const string UnixSocketPathKey = "kestrel:socketPath";

        /// <summary>
        /// The permissions for the unix socket.
        /// </summary>
        public const string UnixSocketPermissionsKey = "kestrel:socketPermissions";

        /// <summary>
        /// The cache size of the SQL database, see cache_size.
        /// </summary>
        public const string SqliteCacheSizeKey = "sqlite:cacheSize";

        /// <summary>
        /// The key for a setting that indicates whether the application should detect network status change.
        /// </summary>
        public const string DetectNetworkChangeKey = "DetectNetworkChange";

        /// <summary>
        /// The key for a setting that constrains every HTTP listener the server opens — the
        /// pre-startup setup server included — to loopback, for the whole life of the process.
        /// </summary>
        /// <remarks>
        /// This is the activation switch for secure bootstrap mode (RFC
        /// tesserafin/tesserafin#241, slice R0-B). It is read from the startup
        /// configuration, which is built at <c>Program.StartApp</c> BEFORE the setup server binds
        /// its first socket, so the answer is known before anything can be reached. It is
        /// deliberately NOT part of <c>network.xml</c>: the startup wizard writes that file, and an
        /// unauthenticated caller inside the first-time-setup window must not be able to widen the
        /// server's own bind. Set it with <c>TESSERAFIN_network__secureBootstrap=true</c> or from
        /// the startup configuration file; unset it and the ordinary bind derivation returns
        /// unchanged on the next start.
        ///
        /// The mode is a binding constraint and nothing else. It does not make a server publicly
        /// reachable, does not obtain a certificate, and is not evidence of publication readiness;
        /// that question belongs to the publication-readiness evaluator in Tesserafin.Server.
        /// </remarks>
        public const string SecureBootstrapKey = "network:secureBootstrap";

        /// <summary>
        /// Gets a value indicating whether the application should host static web content from the <see cref="IConfiguration"/>.
        /// </summary>
        /// <param name="configuration">The configuration to retrieve the value from.</param>
        /// <returns>The parsed config value.</returns>
        /// <exception cref="FormatException">The config value is not a valid bool string. See <see cref="bool.Parse(string)"/>.</exception>
        public static bool HostWebClient(this IConfiguration configuration)
            => configuration.GetValue<bool>(HostWebClientKey);

        /// <summary>
        /// Whether the server lets the home network find it.
        /// </summary>
        /// <param name="configuration">The configuration given at the start.</param>
        /// <returns><c>true</c> to answer the applications and the browsers that look for it.</returns>
        public static bool IsAutoDiscoveryEnabled(this IConfiguration configuration)
            => configuration.GetValue<bool?>(AutoDiscoveryKey) ?? true;

        /// <summary>Builds the input probe options shared by FFmpeg and ffprobe.</summary>
        /// <param name="configuration">Server defaults.</param>
        /// <param name="analyzeDurationMs">A positive source duration overrides the configured microseconds.</param>
        /// <returns>Options ready to append to the input arguments.</returns>
        public static string GetFFmpegProbeOptions(this IConfiguration configuration, int? analyzeDurationMs)
        {
            var duration = analyzeDurationMs is > 0
                ? (analyzeDurationMs.Value * 1000L).ToString(CultureInfo.InvariantCulture)
                : configuration[FfmpegAnalyzeDurationKey];
            var size = configuration[FfmpegProbeSizeKey];
            return (string.IsNullOrEmpty(duration) ? string.Empty : " -analyzeduration " + duration)
                + (string.IsNullOrEmpty(size) ? string.Empty : " -probesize " + size);
        }

        /// <summary>
        /// Gets a value indicating whether the server should validate FFmpeg during startup.
        /// </summary>
        /// <param name="configuration">The configuration to read the setting from.</param>
        /// <returns><c>true</c> if the server should validate FFmpeg during startup, otherwise <c>false</c>.</returns>
        public static bool GetFFmpegSkipValidation(this IConfiguration configuration)
            => configuration.GetValue<bool>(FfmpegSkipValidationKey);

        /// <summary>
        /// Gets a value indicating whether the server should trade off for performance during FFmpeg image extraction.
        /// </summary>
        /// <param name="configuration">The configuration to read the setting from.</param>
        /// <returns><c>true</c> if the server should trade off for performance during FFmpeg image extraction, otherwise <c>false</c>.</returns>
        public static bool GetFFmpegImgExtractPerfTradeoff(this IConfiguration configuration)
            => configuration.GetValue<bool>(FfmpegImgExtractPerfTradeoffKey);

        /// <summary>
        /// Gets a value indicating whether kestrel should bind to a unix socket from the <see cref="IConfiguration" />.
        /// </summary>
        /// <param name="configuration">The configuration to read the setting from.</param>
        /// <returns><c>true</c> if kestrel should bind to a unix socket, otherwise <c>false</c>.</returns>
        public static bool UseUnixSocket(this IConfiguration configuration)
            => configuration.GetValue<bool>(BindToUnixSocketKey);

        /// <summary>
        /// Gets the path for the unix socket from the <see cref="IConfiguration" />.
        /// </summary>
        /// <param name="configuration">The configuration to read the setting from.</param>
        /// <returns>The unix socket path.</returns>
        public static string? GetUnixSocketPath(this IConfiguration configuration)
            => configuration[UnixSocketPathKey];

        /// <summary>
        /// Gets the permissions for the unix socket from the <see cref="IConfiguration" />.
        /// </summary>
        /// <param name="configuration">The configuration to read the setting from.</param>
        /// <returns>The unix socket permissions.</returns>
        public static string? GetUnixSocketPermissions(this IConfiguration configuration)
            => configuration[UnixSocketPermissionsKey];

        /// <summary>
        /// Gets the cache_size from the <see cref="IConfiguration" />.
        /// </summary>
        /// <param name="configuration">The configuration to read the setting from.</param>
        /// <returns>The sqlite cache size.</returns>
        public static int? GetSqliteCacheSize(this IConfiguration configuration)
            => configuration.GetValue<int?>(SqliteCacheSizeKey);

        /// <summary>
        /// Gets a value indicating whether secure bootstrap mode is active from the <see cref="IConfiguration" />.
        /// </summary>
        /// <remarks>
        /// This is the single activation predicate for the mode. Every listener the server opens
        /// reaches its decision through this method rather than re-reading
        /// <see cref="SecureBootstrapKey"/>, so the setup server and the main server can never
        /// disagree about whether the mode is on.
        /// </remarks>
        /// <param name="configuration">The configuration to read the setting from.</param>
        /// <returns><c>true</c> if every listener must be constrained to loopback, otherwise <c>false</c>.</returns>
        public static bool UseSecureBootstrap(this IConfiguration configuration)
            => configuration.GetValue<bool>(SecureBootstrapKey);

        /// <summary>
        /// Gets the address of the certificate authority from the <see cref="IConfiguration"/>.
        /// </summary>
        /// <param name="configuration">The configuration to read the setting from.</param>
        /// <returns>The address where the authority describes itself (RFC 8555, section 7.1.1).</returns>
        public static Uri GetCertificateAuthority(this IConfiguration configuration)
            => configuration.GetValue<Uri>(CertificateAuthorityKey) ?? new Uri("https://acme-v02.api.letsencrypt.org/directory");
    }
}
