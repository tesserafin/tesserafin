using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Tesserafin.Api.Auth;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Configuration;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.Controllers;

/// <summary>
/// RFC-0012 D8: the anonymous passkey endpoints share a per-address limit. Its own server, so the
/// window is not spent by other tests.
/// </summary>
public sealed class SignInRateLimitTests : IClassFixture<TesserafinApplicationFactory>
{
    private readonly TesserafinApplicationFactory _factory;

    public SignInRateLimitTests(TesserafinApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task OneAddressGets429WithRetryAfterPastTheLimit()
    {
        var admin = _factory.CreateClient();
        admin.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(admin));
        var config = await admin.GetFromJsonAsync<ServerConfiguration>("System/Configuration", JsonDefaults.Options, TestContext.Current.CancellationToken);
        config!.PasskeysEnabled = true;
        config.PasskeyRelyingPartyId = "localhost";
        using (var saved = await admin.PostAsJsonAsync("System/Configuration", config, JsonDefaults.Options, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        }

        var anonymous = _factory.CreateClient();
        for (var i = 0; i < SignInRateLimit.PermitsPerWindow; i++)
        {
            using var ok = await anonymous.PostAsync("Users/AuthenticateWithPasskey/Options", null, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        // The sign-in endpoint shares the bucket: it is refused before reading the body.
        using var limited = await anonymous.PostAsJsonAsync("Users/AuthenticateWithPasskey", new { }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("60", limited.Headers.GetValues("Retry-After").Single());

        // Signed-in endpoints are not limited.
        using var other = await admin.GetAsync("Users/Me", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }
}
