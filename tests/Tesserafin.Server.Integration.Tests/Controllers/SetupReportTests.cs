using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Tesserafin.Api.Models.UserDtos;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Configuration;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.Controllers;

public sealed class SetupReportTests(TesserafinApplicationFactory factory) : IClassFixture<TesserafinApplicationFactory>
{
    private static string? _accessToken;

    [Fact]
    public async Task AnAdministrator_GetsTheReport()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.AddAuthHeader(_accessToken ??= await AuthHelper.CompleteStartupAsync(client));

        var report = await client.GetFromJsonAsync<JsonElement>("System/SetupReport", TestContext.Current.CancellationToken);

        Assert.Equal("Missing", report.GetProperty("Posters").GetString());
        Assert.Equal(JsonValueKind.Array, report.GetProperty("Folders").ValueKind);
        Assert.False(string.IsNullOrEmpty(report.GetProperty("Backups").GetProperty("Path").GetString()));
        Assert.Equal(JsonValueKind.String, report.GetProperty("VideoConversion").GetProperty("Backend").ValueKind);
    }

    [Fact]
    public async Task AnyoneElse_IsRefused()
    {
        using var visitor = factory.CreateClient();
        using var unsigned = await visitor.GetAsync("System/SetupReport", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, unsigned.StatusCode);

        using var user = await CreateOrdinaryUserAsync("setup-report");
        using var report = await user.GetAsync("System/SetupReport", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, report.StatusCode);
        using var key = await user.PostAsJsonAsync("MetadataProviders/Tmdb/CheckKey", new { ApiKey = "none" }, JsonDefaults.Options, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, key.StatusCode);
        using var update = await user.GetAsync("System/Update", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
    }

    [Fact]
    public async Task TheCheckForANewerVersion_CanBeTurnedOff()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.AddAuthHeader(_accessToken ??= await AuthHelper.CompleteStartupAsync(client));
        var configuration = await client.GetFromJsonAsync<ServerConfiguration>("System/Configuration", JsonDefaults.Options, TestContext.Current.CancellationToken);
        Assert.True(configuration!.EnableUpdateCheck);
        configuration.EnableUpdateCheck = false;
        using var saved = await client.PostAsJsonAsync("System/Configuration", configuration, JsonDefaults.Options, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);

        var update = await client.GetFromJsonAsync<JsonElement>("System/Update", TestContext.Current.CancellationToken);

        Assert.Equal("Off", update.GetProperty("State").GetString());
    }

    private async Task<HttpClient> CreateOrdinaryUserAsync(string username)
    {
        using var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.AddAuthHeader(_accessToken ??= await AuthHelper.CompleteStartupAsync(admin));
        using var created = await admin.PostAsJsonAsync("Users/New", new CreateUserByName { Name = username, Password = "setup-test-password" }, JsonDefaults.Options, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "Users/AuthenticateByName");
        request.Headers.TryAddWithoutValidation(AuthHelper.AuthHeaderName, AuthHelper.DummyAuthHeader);
        request.Content = JsonContent.Create(new AuthenticateUserByName { Username = username, Pw = "setup-test-password" }, options: JsonDefaults.Options);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var session = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.AddAuthHeader(session.GetProperty("AccessToken").GetString()!);
        return client;
    }
}
