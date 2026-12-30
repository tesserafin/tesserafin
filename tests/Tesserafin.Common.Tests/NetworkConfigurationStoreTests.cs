using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Tesserafin.Common.Net;
using Xunit;

namespace Tesserafin.Common.Tests;

public sealed class NetworkConfigurationStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tesserafin-certificate-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Theory]
    [InlineData(8096, 8920, true)]
    [InlineData(80, 443, true)]
    [InlineData(0, 8920, false)]
    [InlineData(8096, 65536, false)]
    [InlineData(8096, 8096, false)]
    public void Validate_RefusesPortsThatCannotBeOpened(int http, int https, bool isValid)
        => Assert.Equal(isValid, IsValid(new NetworkConfiguration { InternalHttpPort = http, InternalHttpsPort = https }));

    [Theory]
    [InlineData("", true)]
    [InlineData("media.example.org", true)]
    [InlineData("médiathèque.example.org", true)]
    [InlineData("xn--0.example.org", false)]
    [InlineData("tesserafin", false)]
    [InlineData("tesserafin.", false)]
    [InlineData("203.0.113.5", false)]
    [InlineData("https://media.example.org", false)]
    [InlineData("media.example.org/web", false)]
    [InlineData("media.example.org:443", false)]
    public void Validate_RefusesWhatNoAuthorityCertifies(string domain, bool isValid)
        => Assert.Equal(isValid, IsValid(new NetworkConfiguration { Domain = domain }));

    [Fact]
    public void Validate_ReadsTheNewCertificate()
    {
        var file = WriteCertificate(withKey: true);

        Assert.True(IsValid(new NetworkConfiguration { CertificatePath = file, CertificatePassword = "secret" }));
        Assert.False(IsValid(new NetworkConfiguration { CertificatePath = file, CertificatePassword = "wrong" }));
        Assert.False(IsValid(new NetworkConfiguration { CertificatePath = file + ".missing", CertificatePassword = "secret" }));
        Assert.False(IsValid(new NetworkConfiguration { CertificatePath = WriteCertificate(withKey: false), CertificatePassword = "secret" }));
    }

    [Fact]
    public void Validate_LeavesTheCertificateInUseAlone()
    {
        // A file that disappeared must not block the other settings.
        var current = new NetworkConfiguration { CertificatePath = Path.Join(_folder, "gone.pfx") };

        Assert.True(IsValid(new NetworkConfiguration { CertificatePath = current.CertificatePath, EnableRemoteAccess = true }, current));
    }

    [Fact]
    public void Load_NoPath_GivesNoCertificate()
        => Assert.Null(OwnCertificate.Load(new NetworkConfiguration()));

    private static bool IsValid(NetworkConfiguration updated, NetworkConfiguration? current = null)
    {
        try
        {
            new NetworkConfigurationStore().Validate(current ?? new NetworkConfiguration(), updated);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private string WriteCertificate(bool withKey)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var certificate = new CertificateRequest("CN=media.example.org", key, HashAlgorithmName.SHA256)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var publicPart = X509CertificateLoader.LoadCertificate(certificate.RawData);
        var file = Path.Join(_folder, withKey ? "own.pfx" : "public.pfx");
        File.WriteAllBytes(file, (withKey ? certificate : publicPart).Export(X509ContentType.Pkcs12, "secret"));
        return file;
    }
}
