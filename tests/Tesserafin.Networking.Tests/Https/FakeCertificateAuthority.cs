using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Formats.Asn1;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Networking.Https;

namespace Tesserafin.Networking.Tests.Https;

/// <summary>
/// A certificate authority in memory (RFC 8555). It checks the signatures, and it goes to the port of the server to
/// read the proof, as a real one does. Pebble, the test authority of Let's Encrypt, checked the client by hand.
/// </summary>
internal sealed class FakeCertificateAuthority : HttpMessageHandler, IHttpClientFactory
{
    public const string Directory = "https://authority.test/directory";

    private readonly TimeProvider _time;
    private readonly ECDsa _rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly ECDsa _issuerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly X509Certificate2 _issuer;
    private readonly HashSet<string> _nonces = [];
    private JsonElement _accountKey;
    private JsonElement _identifier;
    private JsonObject? _challengeError;
    private string _status = "pending";
    private string? _certificate;

    public FakeCertificateAuthority(TimeProvider time)
    {
        _time = time;
        var root = new CertificateRequest("CN=Test root", _rootKey, HashAlgorithmName.SHA256);
        root.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        Root = root.CreateSelfSigned(DateTimeOffset.UtcNow.AddYears(-1), DateTimeOffset.UtcNow.AddYears(5));

        var issuer = new CertificateRequest("CN=Test issuer", _issuerKey, HashAlgorithmName.SHA256);
        issuer.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var signed = issuer.Create(Root, DateTimeOffset.UtcNow.AddYears(-1), DateTimeOffset.UtcNow.AddYears(4), [1]);
        _issuer = signed.CopyWithPrivateKey(_issuerKey);
    }

    public X509Certificate2 Root { get; }

    /// <summary>
    /// Gets or sets the port where the server answers.
    /// </summary>
    public int ServerPort { get; set; }

    /// <summary>
    /// Gets or sets the error of the proof, instead of reading it.
    /// </summary>
    public string? Refusal { get; set; }

    /// <summary>
    /// Gets or sets how long to wait before the next order.
    /// </summary>
    public TimeSpan? RetryAfter { get; set; }

    public TimeSpan Life { get; set; } = TimeSpan.FromDays(90);

    /// <summary>
    /// Gets or sets a value indicating whether the next signed request is refused because of its nonce.
    /// </summary>
    public bool ForgetsNonce { get; set; }

    /// <summary>
    /// Gets or sets the address of the home, or <c>null</c> when nobody tells it.
    /// </summary>
    public string? PublicAddress { get; set; } = "203.0.113.5";

    /// <summary>
    /// Gets what was ordered, as <c>type value profile</c>.
    /// </summary>
    public List<string> Orders { get; } = [];

    /// <summary>
    /// Gets what a visitor saw while the server showed its proof.
    /// </summary>
    public string? SeenByVisitor { get; private set; }

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!;
        if (url.Host == "api.ipify.org")
        {
            return PublicAddress is null
                ? throw new HttpRequestException("Nobody answers.")
                : new HttpResponseMessage { Content = new StringContent(PublicAddress) };
        }

        if (request.Method != HttpMethod.Post)
        {
            return url.AbsolutePath == "/directory"
                ? Answer(new JsonObject
                {
                    ["newNonce"] = "https://authority.test/nonce",
                    ["newAccount"] = "https://authority.test/account",
                    ["newOrder"] = "https://authority.test/orders"
                })
                : WithNonce(new HttpResponseMessage());
        }

        if (request.Content!.Headers.ContentType!.ToString() != "application/jose+json")
        {
            return Refuse("malformed");
        }

        var body = JsonElement.Parse(await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        var header = JsonElement.Parse(Base64Url.DecodeFromChars(body.GetProperty("protected").GetString()));
        if (ForgetsNonce || !_nonces.Remove(header.GetProperty("nonce").GetString()!))
        {
            ForgetsNonce = false;
            return Refuse("badNonce");
        }

        if (header.TryGetProperty("jwk", out var key))
        {
            _accountKey = key.Clone();
        }

        if (!IsSigned(body) || header.GetProperty("url").GetString() != url.OriginalString)
        {
            return Refuse("malformed");
        }

        var payload = body.GetProperty("payload").GetString() is { Length: > 0 } text ? JsonElement.Parse(Base64Url.DecodeFromChars(text)) : default;
        switch (url.AbsolutePath)
        {
            case "/account":
                return payload.GetProperty("termsOfServiceAgreed").GetBoolean() ? Answer([], "https://authority.test/account/1") : Refuse("userActionRequired");
            case "/orders" when RetryAfter is { } wait:
                var refusal = Refuse("rateLimited");
                refusal.Headers.RetryAfter = new RetryConditionHeaderValue(wait);
                return refusal;
            case "/orders":
                _identifier = payload.GetProperty("identifiers")[0].Clone();
                Orders.Add($"{_identifier.GetProperty("type")} {_identifier.GetProperty("value")} {(payload.TryGetProperty("profile", out var profile) ? profile.GetString() : "-")}");
                _status = "pending";
                _challengeError = null;
                return Answer(
                    new JsonObject
                    {
                        ["status"] = "pending",
                        ["authorizations"] = new JsonArray("https://authority.test/authorization"),
                        ["finalize"] = "https://authority.test/finalize"
                    },
                    "https://authority.test/order");
            case "/authorization":
                var challenge = new JsonObject { ["type"] = "tls-alpn-01", ["url"] = "https://authority.test/challenge", ["token"] = "a-token" };
                if (_challengeError is not null)
                {
                    challenge["error"] = _challengeError.DeepClone();
                }

                return Answer(new JsonObject
                {
                    ["status"] = _status,
                    ["challenges"] = new JsonArray(new JsonObject { ["type"] = "http-01" }, challenge)
                });
            case "/challenge":
                await CheckProofAsync(cancellationToken).ConfigureAwait(false);
                return Answer([]);
            case "/finalize":
                Issue(Base64Url.DecodeFromChars(payload.GetProperty("csr").GetString()));
                return Answer(new JsonObject { ["status"] = "processing" });
            case "/order":
                return Answer(new JsonObject { ["status"] = "valid", ["certificate"] = "https://authority.test/certificate" });
            case "/certificate":
                return WithNonce(new HttpResponseMessage { Content = new StringContent(_certificate!, new MediaTypeHeaderValue("application/pem-certificate-chain")) });
            default:
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Root.Dispose();
            _issuer.Dispose();
            _rootKey.Dispose();
            _issuerKey.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// Connects to the server.
    /// </summary>
    /// <param name="protocol">The protocol to ask for.</param>
    /// <returns>What the server shows, or <c>null</c> if it ends the connection.</returns>
    public async Task<X509Certificate2?> ConnectAsync(SslApplicationProtocol? protocol = null)
    {
        using var socket = new TcpClient();
        await socket.ConnectAsync(IPAddress.Loopback, ServerPort).ConfigureAwait(false);
        await using var stream = new SslStream(socket.GetStream());
        X509Certificate2? shown = null;
        try
        {
            await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "media.example.org",
                ApplicationProtocols = protocol is { } wanted ? [wanted] : null,
                RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                {
                    shown = certificate is null ? null : X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
                    return shown is not null;
                }
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is System.IO.IOException or System.Security.Authentication.AuthenticationException)
        {
            return null;
        }

        return protocol is { } expected && stream.NegotiatedApplicationProtocol != expected ? null : shown;
    }

    private async Task CheckProofAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Refusal is not null)
        {
            Fail(Refusal);
            return;
        }

        using var proof = await ConnectAsync(new SslApplicationProtocol(AcmeClient.ProofProtocol)).ConfigureAwait(false);
        using var seen = await ConnectAsync().ConfigureAwait(false);
        SeenByVisitor = seen?.Subject;

        var canonicalKey = $$"""{"crv":"P-256","kty":"EC","x":"{{_accountKey.GetProperty("x")}}","y":"{{_accountKey.GetProperty("y")}}"}""";
        var answer = "a-token." + Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalKey)));
        var digest = proof?.Extensions.FirstOrDefault(x => x.Oid!.Value == AcmeClient.ProofExtension && x.Critical);
        if (digest is null
            || !proof!.MatchesHostname(_identifier.GetProperty("value").GetString()!, false, false)
            || !AsnDecoder.ReadOctetString(digest.RawData, AsnEncodingRules.DER, out _).AsSpan().SequenceEqual(SHA256.HashData(Encoding.ASCII.GetBytes(answer))))
        {
            Fail("unauthorized");
            return;
        }

        _status = "valid";
    }

    private void Fail(string type)
    {
        _status = "invalid";
        _challengeError = DescribeError(type);
    }

    private void Issue(byte[] request)
    {
        var wanted = CertificateRequest.LoadSigningRequest(request, HashAlgorithmName.SHA256, CertificateRequestLoadOptions.UnsafeLoadCertificateExtensions);
        var now = _time.GetUtcNow();
        using var certificate = wanted.Create(_issuer, now, now + Life, RandomNumberGenerator.GetBytes(8));
        _certificate = certificate.ExportCertificatePem() + "\n" + _issuer.ExportCertificatePem() + "\n";
    }

    private bool IsSigned(JsonElement body)
    {
        using var key = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint
            {
                X = Base64Url.DecodeFromChars(_accountKey.GetProperty("x").GetString()),
                Y = Base64Url.DecodeFromChars(_accountKey.GetProperty("y").GetString())
            }
        });
        return key.VerifyData(
            Encoding.ASCII.GetBytes(body.GetProperty("protected").GetString() + "." + body.GetProperty("payload").GetString()),
            Base64Url.DecodeFromChars(body.GetProperty("signature").GetString()),
            HashAlgorithmName.SHA256);
    }

    private HttpResponseMessage Refuse(string type)
        => WithNonce(new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent(DescribeError(type).ToJsonString(), new MediaTypeHeaderValue("application/problem+json")) });

    private static JsonObject DescribeError(string type)
        => new() { ["type"] = "urn:ietf:params:acme:error:" + type, ["detail"] = "Details about " + type };

    private HttpResponseMessage Answer(JsonObject body, string? location = null)
    {
        var response = WithNonce(new HttpResponseMessage { Content = new StringContent(body.ToJsonString(), new MediaTypeHeaderValue("application/json")) });
        response.Headers.Location = location is null ? null : new Uri(location);
        return response;
    }

    private HttpResponseMessage WithNonce(HttpResponseMessage response)
    {
        var nonce = Guid.NewGuid().ToString("N");
        _nonces.Add(nonce);
        response.Headers.Add("Replay-Nonce", nonce);
        return response;
    }
}
