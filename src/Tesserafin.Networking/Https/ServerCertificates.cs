using System;
using System.Buffers;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Server.Kestrel.Https;

namespace Tesserafin.Networking.Https;

/// <summary>
/// What the server shows on its HTTPS port. It changes while the server runs.
/// </summary>
public sealed class ServerCertificates
{
    private static readonly object _wantsProof = new();
    private static readonly byte[] _proofProtocol = Encoding.ASCII.GetBytes(AcmeClient.ProofProtocol);

    private volatile SslStreamCertificateContext? _certificate;
    private volatile SslStreamCertificateContext? _proof;

    /// <summary>
    /// Gets or sets a value indicating whether another program has the HTTPS port.
    /// </summary>
    public bool IsPortInUse { get; set; }

    /// <summary>
    /// Shows a certificate to the visitors.
    /// </summary>
    /// <param name="chain">The certificate with its private key, then those that lead to its authority. Without any, the server refuses HTTPS.</param>
    public void Use(X509Certificate2Collection? chain)
        => _certificate = chain is null || chain.Count == 0 ? null : CreateContext(chain[0], chain);

    /// <summary>
    /// Shows a proof to the certificate authority. The visitors do not see it.
    /// </summary>
    /// <param name="proof">The proof, or <c>null</c> when it is no longer needed.</param>
    public void ShowProof(X509Certificate2? proof)
        => _proof = proof is null ? null : CreateContext(proof, null);

    /// <summary>
    /// Lets a port answer with these certificates.
    /// </summary>
    /// <param name="options">The options of the port.</param>
    public void Configure(HttpsConnectionAdapterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Kestrel wants a source of certificates. Without a certificate, this one ends the connection.
        options.ServerCertificateSelector = (_, _) => null;
        options.TlsClientHelloBytesCallback = (connection, hello) =>
        {
            if (_proof is not null && AsksForProof(hello))
            {
                connection.Items[_wantsProof] = true;
            }
        };
        options.OnAuthenticate = (connection, authentication) =>
        {
            var wantsProof = connection.Items.ContainsKey(_wantsProof);
            if ((wantsProof ? _proof : _certificate) is not { } context)
            {
                return;
            }

            authentication.ServerCertificateSelectionCallback = null;
            authentication.ServerCertificateContext = context;
            if (wantsProof)
            {
                authentication.ApplicationProtocols = [new SslApplicationProtocol(AcmeClient.ProofProtocol)];
            }
        };
    }

    // A browser never names this protocol, so looking for its name is enough.
    private static bool AsksForProof(ReadOnlySequence<byte> hello)
        => hello.ToArray().AsSpan().IndexOf(_proofProtocol) >= 0;

    private static SslStreamCertificateContext CreateContext(X509Certificate2 certificate, X509Certificate2Collection? chain)
    {
        // Windows cannot use a private key that is only in memory.
        var usable = OperatingSystem.IsWindows()
            ? X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null)
            : certificate;
        return SslStreamCertificateContext.Create(usable, chain, offline: true);
    }
}
