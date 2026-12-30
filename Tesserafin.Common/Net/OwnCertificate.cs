using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Tesserafin.Common.Net;

/// <summary>
/// The certificate that an administrator gives to the server.
/// </summary>
public static class OwnCertificate
{
    /// <summary>
    /// Loads the certificate.
    /// </summary>
    /// <param name="configuration">The network configuration.</param>
    /// <returns>The certificate with its private key, then the others of the file, or <c>null</c> if none is configured.</returns>
    /// <exception cref="ArgumentException">The file cannot be read, its password is wrong, or it has no private key.</exception>
    public static X509Certificate2Collection? Load(NetworkConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var path = configuration.CertificatePath;
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        X509Certificate2Collection certificates;
        try
        {
            var password = string.IsNullOrWhiteSpace(configuration.CertificatePassword) ? null : configuration.CertificatePassword;
            certificates = X509CertificateLoader.LoadPkcs12CollectionFromFile(path, password, X509KeyStorageFlags.UserKeySet);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new ArgumentException("The certificate cannot be read: " + ex.Message, nameof(configuration), ex);
        }

        var certificate = certificates.FirstOrDefault(x => x.HasPrivateKey)
            ?? throw new ArgumentException("The certificate has no private key.", nameof(configuration));

        // The order in the file is free.
        certificates.Remove(certificate);
        certificates.Insert(0, certificate);
        return certificates;
    }
}
