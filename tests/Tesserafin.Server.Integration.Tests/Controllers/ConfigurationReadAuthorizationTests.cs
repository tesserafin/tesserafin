using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Api.Models.UserDtos;
using Tesserafin.Common.Net;
using Tesserafin.Controller.Configuration;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.LiveTv;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.Controllers;

/// <summary>
/// The configuration of the server holds passwords and paths: administrators read it, and the keys that open everything.
/// </summary>
public sealed class ConfigurationReadAuthorizationTests : IClassFixture<TesserafinApplicationFactory>
{
    private const string Password = "ordinary-test-password";
    private const string GuidePassword = "guide-provider-password";
    private const string CertificatePassword = "certificate-password";

    private static readonly JsonSerializerOptions _jsonOptions = JsonDefaults.Options;
    private static string? _adminToken;
    private readonly TesserafinApplicationFactory _factory;

    public ConfigurationReadAuthorizationTests(TesserafinApplicationFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("System/Configuration", null)]
    [InlineData("System/Configuration/livetv", GuidePassword)]
    [InlineData("System/Configuration/network", CertificatePassword)]
    [InlineData("System/Configuration/database", null)]
    [InlineData("System/Configuration/encoding", null)]
    public async Task OnlyAnAdministratorReadsTheConfiguration(string route, string? secret)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var admin = await AdminAsync();
        StoreSecrets();
        using var ordinary = await OrdinaryUserAsync(admin);

        using var refused = await ordinary.GetAsync(route, cancellationToken);
        var body = await refused.Content.ReadAsStringAsync(cancellationToken);
        Assert.DoesNotContain(secret ?? "\"", body, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        using var read = await admin.GetAsync(route, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Contains(secret ?? "\"", await read.Content.ReadAsStringAsync(cancellationToken), StringComparison.Ordinal);

        using var application = _factory.CreateClient();
        application.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CreateApiKeyAsync(admin, "connected"));
        using var answered = await application.GetAsync(route, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, answered.StatusCode);
    }

    private void StoreSecrets()
    {
        var configuration = _factory.Services.GetRequiredService<IServerConfigurationManager>();
        configuration.SaveConfiguration("livetv", new LiveTvOptions
        {
            ListingProviders = [new ListingsProviderInfo { Id = "guide", Type = "SchedulesDirect", Username = "household", Password = GuidePassword }]
        });
        var network = configuration.GetNetworkConfiguration();
        network.CertificatePassword = CertificatePassword;
        configuration.SaveConfiguration(NetworkConfigurationStore.StoreKey, network);
    }

    private async Task<HttpClient> AdminAsync()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.AddAuthHeader(_adminToken ??= await AuthHelper.CompleteStartupAsync(client));
        return client;
    }

    private async Task<HttpClient> OrdinaryUserAsync(HttpClient admin)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var name = "ordinary-" + Guid.NewGuid().ToString("N");
        using (var created = await admin.PostAsJsonAsync("Users/New", new CreateUserByName { Name = name, Password = Password }, _jsonOptions, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        }

        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "Users/AuthenticateByName");
        request.Headers.TryAddWithoutValidation(AuthHelper.AuthHeaderName, AuthHelper.DummyAuthHeader);
        request.Content = JsonContent.Create(new AuthenticateUserByName { Username = name, Pw = Password }, options: _jsonOptions);
        using var response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var signedIn = await response.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions, cancellationToken);
        client.DefaultRequestHeaders.AddAuthHeader(signedIn.GetProperty("AccessToken").GetString()!);
        return client;
    }
}
