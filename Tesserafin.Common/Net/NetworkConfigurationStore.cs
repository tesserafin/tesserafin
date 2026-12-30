using System;
using System.Globalization;
using Tesserafin.Common.Configuration;

namespace Tesserafin.Common.Net;

/// <summary>
/// A configuration that stores network related settings.
/// </summary>
public class NetworkConfigurationStore : ConfigurationStore, IValidatingConfiguration
{
    /// <summary>
    /// The name of the configuration in the storage.
    /// </summary>
    public const string StoreKey = "network";

    /// <summary>
    /// Initializes a new instance of the <see cref="NetworkConfigurationStore"/> class.
    /// </summary>
    public NetworkConfigurationStore()
    {
        ConfigurationType = typeof(NetworkConfiguration);
        Key = StoreKey;
    }

    /// <summary>
    /// Refuses what would leave the server without a port or without its certificate at the next start.
    /// </summary>
    /// <param name="oldConfig">The configuration in use.</param>
    /// <param name="newConfig">The configuration to save.</param>
    /// <exception cref="ArgumentException">The configuration cannot be used.</exception>
    public void Validate(object oldConfig, object newConfig)
    {
        var current = (NetworkConfiguration)oldConfig;
        var updated = (NetworkConfiguration)newConfig;

        if (updated.InternalHttpPort is < 1 or > ushort.MaxValue || updated.InternalHttpsPort is < 1 or > ushort.MaxValue || updated.InternalHttpPort == updated.InternalHttpsPort)
        {
            throw new ArgumentException("HTTP and HTTPS need two different ports, from 1 to 65535.", nameof(newConfig));
        }

        if (updated.CertificatePath != current.CertificatePath || updated.CertificatePassword != current.CertificatePassword)
        {
            OwnCertificate.Load(updated);
        }

        // The browsers of the server itself can use passkeys on localhost.
        if (!string.IsNullOrEmpty(updated.Domain) && updated.Domain != "localhost" && !IsInternetDomain(updated.Domain))
        {
            throw new ArgumentException("The domain must be a name such as media.example.org.", nameof(newConfig));
        }
    }

    /// <summary>
    /// A certificate authority knows only the names of the Internet: they all have a dot, and a form in ASCII.
    /// </summary>
    private static bool IsInternetDomain(string domain)
    {
        if (Uri.CheckHostName(domain) != UriHostNameType.Dns || !domain.Trim('.').Contains('.', StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            new IdnMapping().GetAscii(domain);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
