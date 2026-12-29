using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.MetadataProviders;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.Controllers;

public sealed class MetadataProvidersControllerTests : IClassFixture<TesserafinApplicationFactory>
{
    private readonly TesserafinApplicationFactory _factory;

    public MetadataProvidersControllerTests(TesserafinApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Settings_AreForAdministrators_AndAreReadBack()
    {
        var token = TestContext.Current.CancellationToken;
        using var admin = _factory.CreateClient();
        admin.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(admin));

        var settings = (await admin.GetFromJsonAsync<MetadataProviderSettings>("MetadataProviders/Settings", JsonDefaults.Options, token))!;
        settings.Omdb.ApiKey = "a-key";
        settings.MusicBrainz.Server = "https://mb.example.org/";
        using var saved = await admin.PostAsJsonAsync("MetadataProviders/Settings", settings, JsonDefaults.Options, token);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);

        var read = (await admin.GetFromJsonAsync<MetadataProviderSettings>("MetadataProviders/Settings", JsonDefaults.Options, token))!;
        Assert.Equal("a-key", read.Omdb.ApiKey);
        Assert.Equal("https://mb.example.org", read.MusicBrainz.Server);

        using var incomplete = await admin.PostAsJsonAsync("MetadataProviders/Settings", new { MusicBrainz = (object?)null }, token);
        Assert.Equal(HttpStatusCode.BadRequest, incomplete.StatusCode);

        using var created = await admin.PostAsJsonAsync("Users/New", new { Name = "viewer", Password = "viewer-password" }, token);
        created.EnsureSuccessStatusCode();
        using var viewer = _factory.CreateClient();
        using var signIn = new HttpRequestMessage(HttpMethod.Post, "Users/AuthenticateByName");
        signIn.Headers.TryAddWithoutValidation(AuthHelper.AuthHeaderName, AuthHelper.DummyAuthHeader);
        signIn.Content = JsonContent.Create(new { Username = "viewer", Pw = "viewer-password" });
        using var session = await viewer.SendAsync(signIn, token);
        using var result = JsonDocument.Parse(await session.Content.ReadAsStringAsync(token));
        viewer.DefaultRequestHeaders.AddAuthHeader(result.RootElement.GetProperty("AccessToken").GetString()!);

        using var refusedRead = await viewer.GetAsync("MetadataProviders/Settings", token);
        Assert.Equal(HttpStatusCode.Forbidden, refusedRead.StatusCode);
        using var refusedWrite = await viewer.PostAsJsonAsync("MetadataProviders/Settings", settings, JsonDefaults.Options, token);
        Assert.Equal(HttpStatusCode.Forbidden, refusedWrite.StatusCode);

        using var anonymous = _factory.CreateClient();
        using var unauthorized = await anonymous.GetAsync("MetadataProviders/Settings", token);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }
}
