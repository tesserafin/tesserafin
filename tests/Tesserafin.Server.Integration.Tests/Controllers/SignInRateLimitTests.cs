using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Tesserafin.Api.Auth;
using Tesserafin.Api.Models.StartupDtos;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Configuration;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.Controllers;

/// <summary>
/// RFC-0012 D8 and #619: the anonymous sign-in endpoints share a per-address limit, and the Quick Connect poll has
/// its own. Each test gets its own server with the production limits, so no window is spent by another test.
/// </summary>
public sealed class SignInRateLimitTests
{
    private static readonly string[] _signInEndpoints =
    [
        "Users/AuthenticateByName",
        "Users/AuthenticateWithQuickConnect",
        "Users/ForgotPassword",
        "Users/ForgotPassword/Pin",
        "QuickConnect/Initiate",
        "Users/AuthenticateWithPasskey/Options",
        "Users/AuthenticateWithPasskey"
    ];

    [Fact]
    public async Task OneAddressGets429WithRetryAfterPastTheLimit()
    {
        await using var factory = new RateLimitedApplicationFactory();
        var admin = await EnablePasskeysAsync(factory);

        // The administrator's password sign-in spent one permit of the same address.
        var anonymous = factory.CreateClient();
        for (var i = 1; i < SignInRateLimit.PermitsPerWindow; i++)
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

    [Fact]
    public async Task PasswordGuessesAreRefusedPastTheLimitEvenWithTheRightPassword()
    {
        await using var factory = new RateLimitedApplicationFactory();
        var setup = factory.CreateClient();
        var user = await setup.GetFromJsonAsync<StartupUserDto>("Startup/User", JsonDefaults.Options, TestContext.Current.CancellationToken);
        using (var complete = await setup.PostAsync("Startup/Complete", null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, complete.StatusCode);
        }

        var anonymous = factory.CreateClient();
        anonymous.DefaultRequestHeaders.TryAddWithoutValidation(AuthHelper.AuthHeaderName, AuthHelper.DummyAuthHeader);
        for (var i = 0; i < SignInRateLimit.PermitsPerWindow; i++)
        {
            using var wrong = await anonymous.PostAsJsonAsync("Users/AuthenticateByName", new { Username = user!.Name, Pw = "wrong-" + i }, TestContext.Current.CancellationToken);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, wrong.StatusCode);
            Assert.NotEqual(HttpStatusCode.OK, wrong.StatusCode);
        }

        using var right = await anonymous.PostAsJsonAsync("Users/AuthenticateByName", new { Username = user!.Name, Pw = user.Password }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.TooManyRequests, right.StatusCode);
        Assert.Equal("60", right.Headers.GetValues("Retry-After").Single());
    }

    [Theory]
    [MemberData(nameof(SignInEndpoints))]
    public async Task EverySignInEndpointSharesTheBucket(string endpoint)
    {
        await using var factory = new RateLimitedApplicationFactory();
        var anonymous = factory.CreateClient();
        for (var i = 0; i < SignInRateLimit.PermitsPerWindow; i++)
        {
            using var spent = await anonymous.PostAsync("QuickConnect/Initiate", null, TestContext.Current.CancellationToken);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, spent.StatusCode);
        }

        using var content = JsonContent.Create(new { });
        using var limited = await anonymous.PostAsync(endpoint, content, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task TheQuickConnectPollHasItsOwnBucket()
    {
        await using var factory = new RateLimitedApplicationFactory();
        var anonymous = factory.CreateClient();

        // A device polls every two seconds: a minute of polling is more than the sign-in bucket holds, and it
        // must neither be refused nor spend that bucket.
        for (var i = 0; i < 30; i++)
        {
            using var poll = await anonymous.GetAsync("QuickConnect/Connect?secret=unknown", TestContext.Current.CancellationToken);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, poll.StatusCode);
        }

        using var initiate = await anonymous.PostAsync("QuickConnect/Initiate", null, TestContext.Current.CancellationToken);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, initiate.StatusCode);

        for (var i = 30; i < SignInRateLimit.PollingPermitsPerWindow; i++)
        {
            using var poll = await anonymous.GetAsync("QuickConnect/Connect?secret=unknown", TestContext.Current.CancellationToken);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, poll.StatusCode);
        }

        using var limited = await anonymous.GetAsync("QuickConnect/Connect?secret=unknown", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("60", limited.Headers.GetValues("Retry-After").Single());
    }

    public static TheoryData<string> SignInEndpoints() => new(_signInEndpoints);

    private static async Task<HttpClient> EnablePasskeysAsync(RateLimitedApplicationFactory factory)
    {
        var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(admin));
        var config = await admin.GetFromJsonAsync<ServerConfiguration>("System/Configuration", JsonDefaults.Options, TestContext.Current.CancellationToken);
        config!.PasskeysEnabled = true;
        config.PasskeyRelyingPartyId = "localhost";
        using var saved = await admin.PostAsJsonAsync("System/Configuration", config, JsonDefaults.Options, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        return admin;
    }

    /// <summary>A server with the production sign-in limits.</summary>
    private sealed class RateLimitedApplicationFactory : TesserafinApplicationFactory
    {
        protected override IEnumerable<KeyValuePair<string, string?>> ConfigurationOverrides => [];
    }
}
