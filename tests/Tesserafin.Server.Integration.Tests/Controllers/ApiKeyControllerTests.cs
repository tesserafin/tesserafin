using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Database.Implementations;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.Controllers;

/// <summary>
/// A token opens a session. Only who receives it knows it: neither the database nor a later answer holds it.
/// </summary>
public sealed class ApiKeyControllerTests : IClassFixture<TesserafinApplicationFactory>
{
    private readonly TesserafinApplicationFactory _factory;

    public ApiKeyControllerTests(TesserafinApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Tokens_AreKnownOnlyToWhoReceivesThem()
    {
        var cancellation = TestContext.Current.CancellationToken;
        using var admin = _factory.CreateClient();
        var session = await AuthHelper.CompleteStartupAsync(admin);
        admin.DefaultRequestHeaders.AddAuthHeader(session);
        var key = await AuthHelper.CreateApiKeyAsync(admin, "home");
        using var home = _factory.CreateClient();
        home.DefaultRequestHeaders.AddAuthHeader(key);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(home));

        var keys = await admin.GetStringAsync("/Auth/Keys", cancellation);
        Assert.DoesNotContain(key, keys, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(session, await admin.GetStringAsync("/Devices", cancellation), StringComparison.OrdinalIgnoreCase);

        await using (var context = await _factory.Services.GetRequiredService<IDbContextFactory<TesserafinDbContext>>().CreateDbContextAsync(cancellation))
        {
            var stored = await context.Devices.Select(device => device.AccessTokenHash).Concat(context.ApiKeys.Select(k => k.AccessTokenHash)).ToListAsync(cancellation);
            Assert.Equal(2, stored.Count);
            foreach (var value in stored)
            {
                // What the database holds signs nobody in.
                using var thief = _factory.CreateClient();
                thief.DefaultRequestHeaders.AddAuthHeader(value);
                Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(thief));
            }
        }

        var id = JsonDocument.Parse(keys).RootElement.GetProperty("Items")[0].GetProperty("Id").GetInt32();
        using var revoked = await admin.DeleteAsync($"/Auth/Keys/{id}", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(home));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(admin));
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/System/Info", TestContext.Current.CancellationToken);
        return response.StatusCode;
    }
}
