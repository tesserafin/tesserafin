#pragma warning disable CS1591
#pragma warning disable CA1819

using System;
using Tesserafin.Model.Dto;

namespace Tesserafin.Model.Configuration;

/// <summary>
/// Represents the server configuration.
/// </summary>
public class ServerConfiguration : BaseApplicationConfiguration
{
    /// <summary>
    /// Gets or sets a value indicating whether to enable prometheus metrics exporting.
    /// </summary>
    public bool EnableMetrics { get; set; } = false;

    /// <summary>
    /// Gets or sets a value indicating whether the server asks GitHub, once a day at most, whether a newer
    /// version is published.
    /// </summary>
    public bool EnableUpdateCheck { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether quick connect is available for use on this server.
    /// </summary>
    public bool QuickConnectAvailable { get; set; } = true;

    /// <summary>
    /// Gets or sets the metadata path.
    /// </summary>
    /// <value>The metadata path.</value>
    public string MetadataPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the preferred metadata language.
    /// </summary>
    /// <value>The preferred metadata language.</value>
    public string PreferredMetadataLanguage { get; set; } = "en";

    /// <summary>
    /// Gets or sets the metadata country code.
    /// </summary>
    /// <value>The metadata country code.</value>
    public string MetadataCountryCode { get; set; } = "US";

    /// <summary>
    /// Gets or sets the delay in seconds that we will wait after a file system change to try and discover what has been added/removed
    /// Some delay is necessary with some items because their creation is not atomic.  It involves the creation of several
    /// different directories and files.
    /// </summary>
    /// <value>The file watcher delay.</value>
    public int LibraryMonitorDelay { get; set; } = 60;

    public string ServerName { get; set; } = string.Empty;

    public string UICulture { get; set; } = "en-US";

    public NameValuePair[] ContentTypes { get; set; } = Array.Empty<NameValuePair>();

    public int RemoteClientBitrateLimit { get; set; }

    public bool EnableFolderView { get; set; } = false;

    /// <summary>
    /// Gets or sets a value indicating whether the lists show a collection in place of the films and the series that it holds.
    /// </summary>
    public bool EnableGroupingIntoCollections { get; set; } = false;
}
