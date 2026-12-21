using System;
using System.Buffers.Binary;
using System.Formats.Cbor;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tesserafin.Server.Integration.Tests;

/// <summary>
/// A WebAuthn authenticator in memory: one ES256 key, "none" attestation, answers shaped like
/// <c>PublicKeyCredential.toJSON()</c>. Lets tests run real ceremonies against the server's verifier.
/// </summary>
public sealed class SoftwareAuthenticator : IDisposable
{
    public const byte FlagUserPresent = 0x01;
    public const byte FlagUserVerified = 0x04;
    public const byte FlagBackupEligible = 0x08;
    public const byte FlagBackedUp = 0x10;
    private const byte FlagAttestedData = 0x40;

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] _credentialId = RandomNumberGenerator.GetBytes(16);

    public SoftwareAuthenticator(Guid aaGuid)
    {
        AaGuid = aaGuid;
    }

    public Guid AaGuid { get; }

    public ReadOnlyMemory<byte> CredentialId => _credentialId;

    public byte Flags { get; set; } = FlagUserPresent | FlagUserVerified | FlagBackupEligible | FlagBackedUp;

    public uint SignCount { get; set; }

    /// <summary>Gets or sets the user handle the authenticator stored at registration.</summary>
    public string? UserHandle { get; set; }

    public static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] FromBase64Url(string value)
    {
        var s = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + ((4 - (s.Length % 4)) % 4), '='));
    }

    /// <summary>Answers creation options the way a browser would after the person approved.</summary>
    /// <param name="options">The creation options the server sent.</param>
    /// <param name="origin">The page origin the browser would report.</param>
    /// <param name="rpIdOverride">A relying-party id to sign for instead of the one in the options.</param>
    /// <returns>The credential, shaped like <c>PublicKeyCredential.toJSON()</c>.</returns>
    public JsonElement Create(JsonElement options, string origin, string? rpIdOverride = null)
    {
        var rpId = rpIdOverride ?? options.GetProperty("rp").GetProperty("id").GetString()!;
        UserHandle = options.GetProperty("user").GetProperty("id").GetString();
        var clientData = Encoding.UTF8.GetBytes(new JsonObject
        {
            ["type"] = "webauthn.create",
            ["challenge"] = options.GetProperty("challenge").GetString(),
            ["origin"] = origin,
            ["crossOrigin"] = false
        }.ToJsonString());

        var authData = AuthenticatorData(rpId, (byte)(Flags | FlagAttestedData), AttestedCredentialData());
        var attestation = new CborWriter(CborConformanceMode.Ctap2Canonical);
        attestation.WriteStartMap(3);
        attestation.WriteTextString("fmt");
        attestation.WriteTextString("none");
        attestation.WriteTextString("attStmt");
        attestation.WriteStartMap(0);
        attestation.WriteEndMap();
        attestation.WriteTextString("authData");
        attestation.WriteByteString(authData);
        attestation.WriteEndMap();

        var id = Base64Url(_credentialId);
        return JsonSerializer.SerializeToElement(new JsonObject
        {
            ["id"] = id,
            ["rawId"] = id,
            ["type"] = "public-key",
            ["response"] = new JsonObject
            {
                ["clientDataJSON"] = Base64Url(clientData),
                ["attestationObject"] = Base64Url(attestation.Encode()),
                ["transports"] = new JsonArray("internal", "hybrid")
            },
            ["clientExtensionResults"] = new JsonObject()
        });
    }

    /// <summary>Answers sign-in options the way a browser would after the person approved, signing with this key.</summary>
    /// <param name="options">The request options the server sent.</param>
    /// <param name="origin">The page origin the browser would report.</param>
    /// <param name="rpIdOverride">A relying-party id to sign for instead of the one in the options.</param>
    /// <returns>The assertion, shaped like <c>PublicKeyCredential.toJSON()</c>.</returns>
    public JsonElement Get(JsonElement options, string origin, string? rpIdOverride = null)
    {
        var rpId = rpIdOverride ?? options.GetProperty("rpId").GetString()!;
        var clientData = Encoding.UTF8.GetBytes(new JsonObject
        {
            ["type"] = "webauthn.get",
            ["challenge"] = options.GetProperty("challenge").GetString(),
            ["origin"] = origin,
            ["crossOrigin"] = false
        }.ToJsonString());

        var authData = AuthenticatorData(rpId, Flags, []);
        var signature = _key.SignData([.. authData, .. SHA256.HashData(clientData)], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        var id = Base64Url(_credentialId);
        return JsonSerializer.SerializeToElement(new JsonObject
        {
            ["id"] = id,
            ["rawId"] = id,
            ["type"] = "public-key",
            ["response"] = new JsonObject
            {
                ["clientDataJSON"] = Base64Url(clientData),
                ["authenticatorData"] = Base64Url(authData),
                ["signature"] = Base64Url(signature),
                ["userHandle"] = UserHandle
            },
            ["clientExtensionResults"] = new JsonObject()
        });
    }

    public void Dispose() => _key.Dispose();

    private byte[] AuthenticatorData(string rpId, byte flags, byte[] attested)
    {
        var counter = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(counter, SignCount);
        return [.. SHA256.HashData(Encoding.UTF8.GetBytes(rpId)), flags, .. counter, .. attested];
    }

    private byte[] AttestedCredentialData()
    {
        var p = _key.ExportParameters(false);
        var cose = new CborWriter(CborConformanceMode.Ctap2Canonical);
        cose.WriteStartMap(5);
        cose.WriteInt32(1);
        cose.WriteInt32(2); // kty: EC2
        cose.WriteInt32(3);
        cose.WriteInt32(-7); // alg: ES256
        cose.WriteInt32(-1);
        cose.WriteInt32(1); // crv: P-256
        cose.WriteInt32(-2);
        cose.WriteByteString(p.Q.X!);
        cose.WriteInt32(-3);
        cose.WriteByteString(p.Q.Y!);
        cose.WriteEndMap();

        var length = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)_credentialId.Length);
        return [.. AaGuid.ToByteArray(bigEndian: true), .. length, .. _credentialId, .. cose.Encode()];
    }
}
