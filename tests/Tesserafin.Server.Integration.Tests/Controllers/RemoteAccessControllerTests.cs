using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Net;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.Controllers;

public sealed class RemoteAccessControllerTests : IClassFixture<TesserafinApplicationFactory>
{
    private const string Route = "System/RemoteAccess";

    private readonly TesserafinApplicationFactory _factory;

    public RemoteAccessControllerTests(TesserafinApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task RemoteAccess_IsForAdministrators_AndOffAtFirst()
    {
        var token = TestContext.Current.CancellationToken;
        using var admin = _factory.CreateClient();
        admin.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(admin));

        var info = (await admin.GetFromJsonAsync<RemoteAccessInfo>(Route, JsonDefaults.Options, token))!;
        Assert.Equal(RemoteAccessState.Off, info.State);
        Assert.Null(info.Address);

        using var created = await admin.PostAsJsonAsync("Users/New", new { Name = "viewer", Password = "viewer-password" }, token);
        created.EnsureSuccessStatusCode();
        using var viewer = _factory.CreateClient();
        using var signIn = new HttpRequestMessage(HttpMethod.Post, "Users/AuthenticateByName");
        signIn.Headers.TryAddWithoutValidation(AuthHelper.AuthHeaderName, AuthHelper.DummyAuthHeader);
        signIn.Content = JsonContent.Create(new { Username = "viewer", Pw = "viewer-password" });
        using var session = await viewer.SendAsync(signIn, token);
        using var result = JsonDocument.Parse(await session.Content.ReadAsStringAsync(token));
        viewer.DefaultRequestHeaders.AddAuthHeader(result.RootElement.GetProperty("AccessToken").GetString()!);
        using var anonymous = _factory.CreateClient();

        foreach (var (client, expected) in new[] { (viewer, HttpStatusCode.Forbidden), (anonymous, HttpStatusCode.Unauthorized) })
        {
            using var read = await client.GetAsync(Route, token);
            Assert.Equal(expected, read.StatusCode);
            using var retry = await client.PostAsync(Route + "/Retry", null, token);
            Assert.Equal(expected, retry.StatusCode);
        }
    }
}
