using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tesserafin.Api.Models.UserDtos;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Passkeys;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.Controllers;

/// <summary>
/// Passkey registration and management over real HTTP (RFC-0012 P1): the full WebAuthn ceremony against a
/// software authenticator, who may reach which endpoint, and the configuration guard on the passkey domain.
/// </summary>
public sealed class PasskeysControllerTests : IClassFixture<TesserafinApplicationFactory>
{
    // localhost is the one host a browser treats as secure over plain http, so the test server can be the origin.
    private const string Origin = "http://localhost";
    private const string Password = "passkey-test-password";

    private readonly TesserafinApplicationFactory _factory;
    private readonly JsonSerializerOptions _jsonOptions = JsonDefaults.Options;
    private static string? _adminToken;

    public PasskeysControllerTests(TesserafinApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ThePasskeyLifecycleRunsOverHttpWithoutExposingKeys()
    {
        var admin = await AdminClientAsync();
        await SetPasskeysAsync(admin, enabled: true, "localhost");
        var info = await admin.GetFromJsonAsync<JsonElement>("System/Info/Public", _jsonOptions, TestContext.Current.CancellationToken);
        Assert.True(info.GetProperty("PasskeysEnabled").GetBoolean());
        Assert.Equal("localhost", info.GetProperty("PasskeyRelyingPartyId").GetString());

        var (alice, aliceId) = await OrdinaryUserAsync("passkey-alice");
        using var authenticator = new SoftwareAuthenticator(Guid.Empty);

        using var begin = await alice.PostAsync("Users/Me/Passkeys/RegistrationOptions", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, begin.StatusCode);
        var ceremony = await begin.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions, TestContext.Current.CancellationToken);
        var options = ceremony.GetProperty("Options");
        Assert.Equal("localhost", options.GetProperty("rp").GetProperty("id").GetString());

        using var registered = await alice.PostAsJsonAsync(
            "Users/Me/Passkeys",
            new { CeremonyId = Guid.Parse(ceremony.GetProperty("CeremonyId").GetString()!), Credential = authenticator.Create(options, Origin), Name = "Alice's phone" },
            _jsonOptions,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
        var body = await registered.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("PublicKey", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CredentialId", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(SoftwareAuthenticator.Base64Url(authenticator.CredentialId.ToArray()), body, StringComparison.Ordinal);
        var passkey = JsonSerializer.Deserialize<PasskeyDto>(body, _jsonOptions)!;
        Assert.Equal("Alice's phone", passkey.Name);

        // The same answer cannot be replayed.
        using (var replay = await alice.PostAsJsonAsync(
            "Users/Me/Passkeys",
            new { CeremonyId = Guid.Parse(ceremony.GetProperty("CeremonyId").GetString()!), Credential = authenticator.Create(options, Origin) },
            _jsonOptions,
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        }

        using (var renamed = await alice.PatchAsJsonAsync($"Users/Me/Passkeys/{passkey.Id}", new RenamePasskeyRequest { Name = "Work phone" }, _jsonOptions, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        }

        var seenByAdmin = await admin.GetFromJsonAsync<PasskeyDto[]>($"Users/{aliceId}/Passkeys", _jsonOptions, TestContext.Current.CancellationToken);
        Assert.Equal("Work phone", Assert.Single(seenByAdmin!).Name);

        using (var revoke = await admin.DeleteAsync($"Users/{aliceId}/Passkeys", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        }

        Assert.Empty((await alice.GetFromJsonAsync<PasskeyDto[]>("Users/Me/Passkeys", _jsonOptions, TestContext.Current.CancellationToken))!);
    }

    [Fact]
    public async Task OnlyThePersonRegistersAndOnlyAnAdministratorReachesSomeoneElsesPasskeys()
    {
        var admin = await AdminClientAsync();
        await SetPasskeysAsync(admin, enabled: true, "localhost");
        var anonymous = _factory.CreateClient();
        using (var r = await anonymous.PostAsync("Users/Me/Passkeys/RegistrationOptions", null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        }

        using (var r = await anonymous.GetAsync("Users/Me/Passkeys", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        }

        var (bob, _) = await OrdinaryUserAsync("passkey-bob");
        var (_, carolId) = await OrdinaryUserAsync("passkey-carol");
        using (var r = await bob.GetAsync($"Users/{carolId}/Passkeys", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        }

        using (var r = await bob.DeleteAsync($"Users/{carolId}/Passkeys", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        }

        using (var r = await bob.DeleteAsync($"Users/{carolId}/Passkeys/{Guid.NewGuid()}", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        }

        using (var r = await bob.DeleteAsync($"Users/Me/Passkeys/{Guid.NewGuid()}", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        }
    }

    [Fact]
    public async Task AnIpAddressIsRefusedAsThePasskeyDomainAndOffMeansNotFound()
    {
        var admin = await AdminClientAsync();
        await SetPasskeysAsync(admin, enabled: false, null);

        var config = await admin.GetFromJsonAsync<ServerConfiguration>("System/Configuration", _jsonOptions, TestContext.Current.CancellationToken);
        config!.PasskeysEnabled = true;
        config.PasskeyRelyingPartyId = "192.168.1.20";
        using (var refused = await admin.PostAsJsonAsync("System/Configuration", config, _jsonOptions, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        var stored = await admin.GetFromJsonAsync<ServerConfiguration>("System/Configuration", _jsonOptions, TestContext.Current.CancellationToken);
        Assert.False(stored!.PasskeysEnabled);
        var info = await admin.GetFromJsonAsync<JsonElement>("System/Info/Public", _jsonOptions, TestContext.Current.CancellationToken);
        Assert.False(info.GetProperty("PasskeysEnabled").GetBoolean());

        using var begin = await admin.PostAsync("Users/Me/Passkeys/RegistrationOptions", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, begin.StatusCode);
    }

    [Fact]
    public async Task APasskeySignsInWithoutAUsernameAndOpensARealSession()
    {
        var admin = await AdminClientAsync();
        await SetPasskeysAsync(admin, enabled: true, "localhost");
        var (alice, aliceId) = await OrdinaryUserAsync("passkey-signin");
        using var authenticator = new SoftwareAuthenticator(Guid.Empty);
        await RegisterAsync(alice, authenticator);

        var result = await SignInAsync(authenticator, HttpStatusCode.OK);
        var token = result!.Value.GetProperty("AccessToken").GetString()!;
        var session = _factory.CreateClient();
        session.DefaultRequestHeaders.AddAuthHeader(token);
        var me = await session.GetFromJsonAsync<JsonElement>("Users/Me", _jsonOptions, TestContext.Current.CancellationToken);
        Assert.Equal(aliceId, Guid.Parse(me.GetProperty("Id").GetString()!));

        var passkey = Assert.Single((await session.GetFromJsonAsync<PasskeyDto[]>("Users/Me/Passkeys", _jsonOptions, TestContext.Current.CancellationToken))!);
        Assert.NotNull(passkey.LastUsedAt);
        Assert.Equal("Apple II", passkey.LastUsedDeviceName);
    }

    [Fact]
    public async Task FailedPasskeyAssertionsLockTheAccountLikeWrongPasswords()
    {
        var admin = await AdminClientAsync();
        await SetPasskeysAsync(admin, enabled: true, "localhost");
        var (bob, bobId) = await OrdinaryUserAsync("passkey-lockout");
        using var authenticator = new SoftwareAuthenticator(Guid.Empty);
        await RegisterAsync(bob, authenticator);

        var user = await admin.GetFromJsonAsync<JsonElement>($"Users/{bobId}", _jsonOptions, TestContext.Current.CancellationToken);
        var policy = JsonNode.Parse(user.GetProperty("Policy").GetRawText())!;
        policy["LoginAttemptsBeforeLockout"] = 2;
        using (var saved = await admin.PostAsync($"Users/{bobId}/Policy", new StringContent(policy.ToJsonString(), Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        }

        // A known passkey answering from a page on another origin fails, twice.
        await SignInAsync(authenticator, HttpStatusCode.Unauthorized, origin: "http://localhost.evil.example");
        await SignInAsync(authenticator, HttpStatusCode.Unauthorized, origin: "http://localhost.evil.example");

        // The account is now disabled: even a valid assertion is refused by the policy.
        await SignInAsync(authenticator, HttpStatusCode.Forbidden);
        var after = await admin.GetFromJsonAsync<JsonElement>($"Users/{bobId}", _jsonOptions, TestContext.Current.CancellationToken);
        Assert.True(after.GetProperty("Policy").GetProperty("IsDisabled").GetBoolean());
    }

    private async Task RegisterAsync(HttpClient client, SoftwareAuthenticator authenticator)
    {
        using var begin = await client.PostAsync("Users/Me/Passkeys/RegistrationOptions", null, TestContext.Current.CancellationToken);
        var ceremony = await begin.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions, TestContext.Current.CancellationToken);
        using var registered = await client.PostAsJsonAsync(
            "Users/Me/Passkeys",
            new { CeremonyId = Guid.Parse(ceremony.GetProperty("CeremonyId").GetString()!), Credential = authenticator.Create(ceremony.GetProperty("Options"), Origin) },
            _jsonOptions,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
    }

    private async Task<JsonElement?> SignInAsync(SoftwareAuthenticator authenticator, HttpStatusCode expected, string origin = Origin)
    {
        var anonymous = _factory.CreateClient();
        using var begin = new HttpRequestMessage(HttpMethod.Post, "Users/AuthenticateWithPasskey/Options");
        using var options = await anonymous.SendAsync(begin, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        var ceremony = await options.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions, TestContext.Current.CancellationToken);

        using var request = new HttpRequestMessage(HttpMethod.Post, "Users/AuthenticateWithPasskey");
        request.Headers.TryAddWithoutValidation(AuthHelper.AuthHeaderName, AuthHelper.DummyAuthHeader);
        request.Content = JsonContent.Create(
            new { CeremonyId = Guid.Parse(ceremony.GetProperty("CeremonyId").GetString()!), Credential = authenticator.Get(ceremony.GetProperty("Options"), origin) },
            options: _jsonOptions);
        using var response = await anonymous.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(expected, response.StatusCode);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions, TestContext.Current.CancellationToken)
            : null;
    }

    private async Task SetPasskeysAsync(HttpClient admin, bool enabled, string? rpId)
    {
        var config = await admin.GetFromJsonAsync<ServerConfiguration>("System/Configuration", _jsonOptions, TestContext.Current.CancellationToken);
        config!.PasskeysEnabled = enabled;
        config.PasskeyRelyingPartyId = rpId;
        config.PasskeyAllowedOrigins = [];
        using var saved = await admin.PostAsJsonAsync("System/Configuration", config, _jsonOptions, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
    }

    private async Task<HttpClient> AdminClientAsync()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.AddAuthHeader(_adminToken ??= await AuthHelper.CompleteStartupAsync(client));
        return client;
    }

    private async Task<(HttpClient Client, Guid UserId)> OrdinaryUserAsync(string username)
    {
        var admin = await AdminClientAsync();
        using (var created = await admin.PostAsJsonAsync("Users/New", new CreateUserByName { Name = username, Password = Password }, _jsonOptions, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        }

        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "Users/AuthenticateByName");
        request.Headers.TryAddWithoutValidation(AuthHelper.AuthHeaderName, AuthHelper.DummyAuthHeader);
        request.Content = JsonContent.Create(new AuthenticateUserByName { Username = username, Pw = Password }, options: _jsonOptions);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions, TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.AddAuthHeader(payload.GetProperty("AccessToken").GetString()!);
        return (client, Guid.Parse(payload.GetProperty("User").GetProperty("Id").GetString()!));
    }
}
