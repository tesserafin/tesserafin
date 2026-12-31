namespace Tesserafin.Common.Net
{
    /// <summary>
    /// Registered http client names.
    /// </summary>
    public static class NamedClient
    {
        /// <summary>
        /// Gets the value for the default named http client which implements happy eyeballs.
        /// </summary>
        public const string Default = nameof(Default);

        /// <summary>
        /// Gets the value for the MusicBrainz named http client.
        /// </summary>
        public const string MusicBrainz = nameof(MusicBrainz);

        /// <summary>
        /// Gets the value for the DLNA named http client.
        /// </summary>
        public const string Dlna = nameof(Dlna);

        /// <summary>
        /// Non happy eyeballs implementation.
        /// </summary>
        public const string DirectIp = nameof(DirectIp);

        /// <summary>
        /// The Jellyfin import client: no redirects, no proxy, bounded time (RFC-0010 §3.1).
        /// </summary>
        public const string Adoption = nameof(Adoption);

        /// <summary>
        /// Gets the value for the named http client that tells other applications what happens.
        /// </summary>
        public const string Webhooks = nameof(Webhooks);
    }
}
