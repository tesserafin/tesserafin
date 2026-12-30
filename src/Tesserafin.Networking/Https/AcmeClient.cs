using System;
using System.Buffers.Text;
using System.Formats.Asn1;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Tesserafin.Networking.Https;

/// <summary>
/// Asks a certificate authority for a certificate (ACME, RFC 8555). The server proves its name on its HTTPS port
/// (TLS-ALPN-01, RFC 8737), the only port that has to be reached from outside.
/// </summary>
/// <param name="http">Reaches the authority.</param>
/// <param name="directory">The address where the authority describes itself.</param>
/// <param name="accountKey">The P-256 key that the authority knows the server by.</param>
internal sealed class AcmeClient(HttpClient http, Uri directory, ECDsa accountKey)
{
    /// <summary>
    /// The protocol that the authority asks for when it wants the proof (RFC 8737, section 6.2).
    /// </summary>
    internal const string ProofProtocol = "acme-tls/1";

    /// <summary>
    /// The extension of the certificate that carries the proof (RFC 8737, section 6.1).
    /// </summary>
    internal const string ProofExtension = "1.3.6.1.5.5.7.1.31";

    /// <summary>
    /// An authority gives a certificate to an address only if it expires within days, and it has a profile for this.
    /// </summary>
    private const string AddressProfile = "shortlived";

    private const int BadNonceRetries = 3;

    private static readonly TimeSpan _defaultPoll = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _longestPoll = TimeSpan.FromSeconds(30);

    private string? _nonce;
    private string? _newNonce;
    private string? _account;

    /// <summary>
    /// Gets a certificate.
    /// </summary>
    /// <param name="name">The domain or the IP address of the server, as it is reached from outside.</param>
    /// <param name="certificateKey">The key of the certificate.</param>
    /// <param name="showProof">Receives what the server must answer to those who ask for <see cref="ProofProtocol"/>.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    /// <returns>The certificate and those that lead to the authority, in PEM.</returns>
    /// <exception cref="AcmeException">The authority refused.</exception>
    public async Task<string> OrderAsync(
        string name,
        ECDsa certificateKey,
        Action<X509Certificate2> showProof,
        CancellationToken cancellationToken)
    {
        var services = await GetDirectoryAsync(cancellationToken).ConfigureAwait(false);
        _newNonce = Read(services, "newNonce");
        _account = (await PostAsync(Read(services, "newAccount"), new JsonObject { ["termsOfServiceAgreed"] = true }, cancellationToken).ConfigureAwait(false)).Location;

        var isAddress = IPAddress.TryParse(name, out var address);
        var wanted = new JsonObject
        {
            ["identifiers"] = new JsonArray(new JsonObject { ["type"] = isAddress ? "ip" : "dns", ["value"] = name })
        };
        if (isAddress)
        {
            wanted["profile"] = AddressProfile;
        }

        var order = await PostAsync(Read(services, "newOrder"), wanted, cancellationToken).ConfigureAwait(false);
        var orderUrl = order.Location ?? throw new AcmeException("The certificate authority gave no address for the order.");
        foreach (var authorization in order.Body.GetProperty("authorizations").EnumerateArray())
        {
            await ProveAsync(authorization.GetString()!, name, address, showProof, cancellationToken).ConfigureAwait(false);
        }

        var request = new CertificateRequest(new X500DistinguishedName(string.Empty), certificateKey, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(DescribeName(name, address, isCritical: true));
        await PostAsync(
            Read(order.Body, "finalize"),
            new JsonObject { ["csr"] = Base64Url.EncodeToString(request.CreateSigningRequest()) },
            cancellationToken).ConfigureAwait(false);

        var done = await WaitUntilValidAsync(orderUrl, cancellationToken).ConfigureAwait(false);
        return (await PostAsync(Read(done, "certificate"), null, cancellationToken).ConfigureAwait(false)).Text;
    }

    private static string Read(JsonElement body, string property)
        => body.TryGetProperty(property, out var value) && value.GetString() is { } text
            ? text
            : throw new AcmeException($"The answer of the certificate authority has no \"{property}\".");

    private static X509Extension DescribeName(string name, IPAddress? address, bool isCritical)
    {
        var builder = new SubjectAlternativeNameBuilder();
        if (address is null)
        {
            builder.AddDnsName(name);
        }
        else
        {
            builder.AddIpAddress(address);
        }

        return builder.Build(isCritical);
    }

    private static X509Certificate2 CreateProof(string name, IPAddress? address, string answer)
    {
        var digest = new AsnWriter(AsnEncodingRules.DER);
        digest.WriteOctetString(SHA256.HashData(Encoding.ASCII.GetBytes(answer)));

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Proof for the certificate authority", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(DescribeName(name, address, isCritical: false));
        request.CertificateExtensions.Add(new X509Extension(ProofExtension, digest.Encode(), critical: true));

        var now = DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
    }

    private async Task<JsonElement> GetDirectoryAsync(CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(directory, cancellationToken).ConfigureAwait(false);
        return (await ReadAnswerAsync(response, cancellationToken).ConfigureAwait(false)).Body;
    }

    private async Task ProveAsync(string url, string name, IPAddress? address, Action<X509Certificate2> showProof, CancellationToken cancellationToken)
    {
        var authorization = (await PostAsync(url, null, cancellationToken).ConfigureAwait(false)).Body;
        if (Read(authorization, "status") == "valid")
        {
            // Proven a short time ago.
            return;
        }

        var challenge = authorization.GetProperty("challenges").EnumerateArray().FirstOrDefault(x => Read(x, "type") == "tls-alpn-01");
        if (challenge.ValueKind == JsonValueKind.Undefined)
        {
            throw new AcmeException("The certificate authority does not accept a proof on the HTTPS port.");
        }

        var thumbprint = Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(DescribeAccountKey().ToJsonString())));
        showProof(CreateProof(name, address, Read(challenge, "token") + "." + thumbprint));

        await PostAsync(Read(challenge, "url"), [], cancellationToken).ConfigureAwait(false);
        await WaitUntilValidAsync(url, cancellationToken).ConfigureAwait(false);
    }

    private async Task<JsonElement> WaitUntilValidAsync(string url, CancellationToken cancellationToken)
    {
        while (true)
        {
            var answer = await PostAsync(url, null, cancellationToken).ConfigureAwait(false);
            switch (Read(answer.Body, "status"))
            {
                case "valid":
                    return answer.Body;
                case "pending" or "processing" or "ready":
                    var delay = answer.RetryAfter ?? _defaultPoll;
                    await Task.Delay(delay < _longestPoll ? delay : _longestPoll, cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    throw DescribeFailure(answer.Body);
            }
        }
    }

    private static AcmeException DescribeFailure(JsonElement body)
    {
        // An authorization has the error in the challenge that failed, an order has it at its top.
        if (body.TryGetProperty("error", out var error))
        {
            return CreateException(error, null);
        }

        if (body.TryGetProperty("challenges", out var challenges))
        {
            foreach (var challenge in challenges.EnumerateArray())
            {
                if (challenge.TryGetProperty("error", out error))
                {
                    return CreateException(error, null);
                }
            }
        }

        return new AcmeException("The certificate authority did not accept the proof.");
    }

    private static AcmeException CreateException(JsonElement error, TimeSpan? retryAfter)
        => new(
            error.TryGetProperty("type", out var type) ? type.GetString() ?? "unknown" : "unknown",
            error.TryGetProperty("detail", out var detail) ? detail.GetString() ?? string.Empty : string.Empty,
            retryAfter);

    /// <summary>
    /// Describes the account key as RFC 7638 wants it for the thumbprint: only the required members, in this order.
    /// </summary>
    private JsonObject DescribeAccountKey()
    {
        var point = accountKey.ExportParameters(includePrivateParameters: false).Q;
        return new JsonObject
        {
            ["crv"] = "P-256",
            ["kty"] = "EC",
            ["x"] = Base64Url.EncodeToString(point.X),
            ["y"] = Base64Url.EncodeToString(point.Y)
        };
    }

    /// <summary>
    /// Sends a signed request.
    /// </summary>
    /// <param name="url">Where to send it.</param>
    /// <param name="payload">What to send, or <c>null</c> to read.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    private async Task<Answer> PostAsync(string url, JsonObject? payload, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            var header = new JsonObject
            {
                ["alg"] = "ES256",
                ["nonce"] = await TakeNonceAsync(cancellationToken).ConfigureAwait(false),
                ["url"] = url
            };
            if (_account is null)
            {
                header["jwk"] = DescribeAccountKey();
            }
            else
            {
                header["kid"] = _account;
            }

            var protectedPart = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(header.ToJsonString()));
            var payloadPart = payload is null ? string.Empty : Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payload.ToJsonString()));
            var signature = accountKey.SignData(Encoding.ASCII.GetBytes(protectedPart + "." + payloadPart), HashAlgorithmName.SHA256);
            var body = new JsonObject
            {
                ["protected"] = protectedPart,
                ["payload"] = payloadPart,
                ["signature"] = Base64Url.EncodeToString(signature)
            };

            // The authority refuses this type with a charset, which StringContent would add.
            using var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body.ToJsonString()));
            content.Headers.ContentType = new MediaTypeHeaderValue("application/jose+json");
            using var response = await http.PostAsync(url, content, cancellationToken).ConfigureAwait(false);
            KeepNonce(response);
            try
            {
                return await ReadAnswerAsync(response, cancellationToken).ConfigureAwait(false);
            }
            catch (AcmeException ex) when (ex.ErrorType == "badNonce" && attempt < BadNonceRetries)
            {
                // The refusal came with a new nonce.
            }
        }
    }

    private async Task<string> TakeNonceAsync(CancellationToken cancellationToken)
    {
        if (_nonce is null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, _newNonce);
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            KeepNonce(response);
        }

        var nonce = _nonce ?? throw new AcmeException("The certificate authority gave no nonce.");
        _nonce = null;
        return nonce;
    }

    private void KeepNonce(HttpResponseMessage response)
        => _nonce = response.Headers.TryGetValues("Replay-Nonce", out var values) ? values.First() : null;

    private static async Task<Answer> ReadAnswerAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var retryAfter = response.Headers.RetryAfter is { } header
            ? header.Delta ?? header.Date - DateTimeOffset.UtcNow
            : null;

        var body = default(JsonElement);
        if (response.Content.Headers.ContentType?.MediaType?.EndsWith("json", StringComparison.OrdinalIgnoreCase) == true)
        {
            try
            {
                body = JsonElement.Parse(text);
            }
            catch (JsonException ex)
            {
                throw new AcmeException("The certificate authority gave an answer that cannot be read.", ex);
            }
        }

        if (!response.IsSuccessStatusCode)
        {
            throw body.ValueKind == JsonValueKind.Object
                ? CreateException(body, retryAfter)
                : new AcmeException("unavailable", $"The certificate authority answered with the status {(int)response.StatusCode}.", retryAfter);
        }

        return new Answer(body, text, response.Headers.Location?.OriginalString, retryAfter > TimeSpan.Zero ? retryAfter : null);
    }

    private sealed record Answer(JsonElement Body, string Text, string? Location, TimeSpan? RetryAfter);
}
