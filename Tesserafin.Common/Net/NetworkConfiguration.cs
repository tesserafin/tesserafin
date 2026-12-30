#pragma warning disable CA1819 // Properties should not return arrays

using System;

namespace Tesserafin.Common.Net;

/// <summary>
/// The network settings of the server.
/// </summary>
public class NetworkConfiguration
{
    /// <summary>
    /// The default value for <see cref="InternalHttpPort"/>.
    /// </summary>
    public const int DefaultHttpPort = 8096;

    /// <summary>
    /// The default value for <see cref="InternalHttpsPort"/>.
    /// </summary>
    public const int DefaultHttpsPort = 8920;

    private string _baseUrl = string.Empty;

    /// <summary>
    /// Gets or sets a value used to specify the URL prefix that your Tesserafin instance can be accessed at.
    /// </summary>
    public string BaseUrl
    {
        get => _baseUrl;
        set
        {
            // Normalize the start of the string
            if (string.IsNullOrWhiteSpace(value))
            {
                // If baseUrl is empty, set an empty prefix string
                _baseUrl = string.Empty;
                return;
            }

            if (value[0] != '/')
            {
                // If baseUrl was not configured with a leading slash, append one for consistency
                value = "/" + value;
            }

            // Normalize the end of the string
            if (value[^1] == '/')
            {
                // If baseUrl was configured with a trailing slash, remove it for consistency
                value = value.Remove(value.Length - 1);
            }

            _baseUrl = value;
        }
    }

    /// <summary>
    /// Gets or sets the path of the administrator's own certificate, with its private key. The server listens to HTTPS once
    /// it has one.
    /// </summary>
    public string CertificatePath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the password required to access the X.509 certificate data in the file specified by <see cref="CertificatePath"/>.
    /// </summary>
    public string CertificatePassword { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the internal HTTP server port.
    /// </summary>
    /// <value>The HTTP server port.</value>
    public int InternalHttpPort { get; set; } = DefaultHttpPort;

    /// <summary>
    /// Gets or sets the internal HTTPS server port.
    /// </summary>
    /// <value>The HTTPS server port.</value>
    public int InternalHttpsPort { get; set; } = DefaultHttpsPort;

    /// <summary>
    /// Gets or sets a value indicating whether devices outside the home reach the server.
    /// </summary>
    public bool EnableRemoteAccess { get; set; }

    /// <summary>
    /// Gets or sets the domain that leads to the home, such as <c>media.example.org</c>. When empty, the server uses
    /// its address on the Internet.
    /// </summary>
    public string Domain { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the subnets that make up the home network. When empty, the server finds them.
    /// </summary>
    public string[] LocalNetworkSubnets { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Gets or sets the known proxies.
    /// </summary>
    public string[] KnownProxies { get; set; } = Array.Empty<string>();
}
