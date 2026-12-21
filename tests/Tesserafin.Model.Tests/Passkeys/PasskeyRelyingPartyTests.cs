using Tesserafin.Model.Configuration;
using Tesserafin.Model.Passkeys;
using Xunit;

namespace Tesserafin.Model.Tests.Passkeys;

public class PasskeyRelyingPartyTests
{
    [Theory]
    [InlineData("media.example.org")]
    [InlineData("example.org")]
    [InlineData("localhost")]
    public void AcceptsDomainNames(string rpId) => Assert.Null(PasskeyRelyingParty.ValidateRelyingPartyId(rpId));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("192.168.1.20")]
    [InlineData("::1")]
    [InlineData("Media.Example.org")]
    [InlineData(" media.example.org")]
    [InlineData("https://media.example.org")]
    [InlineData("media.example.org:8920")]
    [InlineData("nas")]
    public void RefusesAnythingButALowerCaseDomainName(string? rpId) => Assert.NotNull(PasskeyRelyingParty.ValidateRelyingPartyId(rpId));

    [Theory]
    [InlineData("https://media.example.org")]
    [InlineData("https://media.example.org:8920")]
    [InlineData("https://tv.media.example.org")]
    [InlineData("https://media.example.org/")]
    public void AcceptsSecureOriginsOnTheDomain(string origin) => Assert.Null(PasskeyRelyingParty.ValidateOrigin(origin, "media.example.org"));

    [Theory]
    [InlineData("http://media.example.org")]
    [InlineData("https://example.org")]
    [InlineData("https://evilmedia.example.org.attacker.net")]
    [InlineData("https://notmedia.example.org")]
    [InlineData("https://media.example.org/web")]
    [InlineData("media.example.org")]
    public void RefusesInsecureOrOffDomainOrigins(string origin) => Assert.NotNull(PasskeyRelyingParty.ValidateOrigin(origin, "media.example.org"));

    [Fact]
    public void PlainHttpIsOnlyAcceptedOnLocalhost()
    {
        Assert.Null(PasskeyRelyingParty.ValidateOrigin("http://localhost:8096", "localhost"));
        Assert.Equal(["http://localhost"], PasskeyRelyingParty.AllowedOrigins(new ServerConfiguration { PasskeysEnabled = true, PasskeyRelyingPartyId = "localhost" }));
    }

    [Fact]
    public void EnablingNeedsAValidDomainAndOrigins()
    {
        Assert.Empty(PasskeyRelyingParty.Validate(new ServerConfiguration()));
        Assert.NotEmpty(PasskeyRelyingParty.Validate(new ServerConfiguration { PasskeysEnabled = true }));
        Assert.NotEmpty(PasskeyRelyingParty.Validate(new ServerConfiguration { PasskeyRelyingPartyId = "10.0.0.2" }));
        Assert.NotEmpty(PasskeyRelyingParty.Validate(new ServerConfiguration
        {
            PasskeysEnabled = true,
            PasskeyRelyingPartyId = "media.example.org",
            PasskeyAllowedOrigins = ["https://media.example.org:8920", "https://other.example"]
        }));

        var ok = new ServerConfiguration
        {
            PasskeysEnabled = true,
            PasskeyRelyingPartyId = "media.example.org",
            PasskeyAllowedOrigins = ["https://media.example.org:8920/"]
        };
        Assert.Empty(PasskeyRelyingParty.Validate(ok));
        Assert.True(PasskeyRelyingParty.IsActive(ok));
        Assert.Equal(["https://media.example.org:8920"], PasskeyRelyingParty.AllowedOrigins(ok));
        Assert.Equal(["https://media.example.org"], PasskeyRelyingParty.AllowedOrigins(new ServerConfiguration { PasskeysEnabled = true, PasskeyRelyingPartyId = "media.example.org" }));
    }
}
