using System;
using System.IO;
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
    /// <returns>The certificate with its private key, or <c>null</c> if none is configured.</returns>
    /// <exception cref="ArgumentException">The file cannot be read, its password is wrong, or it has no private key.</exception>
    public static X509Certificate2? Load(NetworkConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var path = configuration.CertificatePath;
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        X509Certificate2 certificate;
        try
        {
            var password = string.IsNullOrWhiteSpace(configuration.CertificatePassword) ? null : configuration.CertificatePassword;
            certificate = X509CertificateLoader.LoadPkcs12FromFile(path, password, X509KeyStorageFlags.UserKeySet);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new ArgumentException("The certificate cannot be read: " + ex.Message, nameof(configuration), ex);
        }

        if (!certificate.HasPrivateKey)
        {
            certificate.Dispose();
            throw new ArgumentException("The certificate has no private key.", nameof(configuration));
        }

        return certificate;
    }
}
