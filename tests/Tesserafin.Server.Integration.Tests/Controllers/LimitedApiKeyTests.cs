using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Api.Auth;
using Tesserafin.Controller.Net;
using Tesserafin.Data.Enums;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.Controllers;

/// <summary>
/// The key of an application that has one thing to say opens that and nothing else.
/// </summary>
public sealed class LimitedApiKeyTests(TesserafinApplicationFactory factory) : IClassFixture<TesserafinApplicationFactory>
{
    [Fact]
    public async Task ALimitedKey_OpensNothingElse()
    {
        var cancellation = TestContext.Current.CancellationToken;
        using var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(admin));
        var key = await AuthHelper.CreateApiKeyAsync(admin, "series", ApiKeyAccess.LibraryChanges);
        using var series = factory.CreateClient();
        series.DefaultRequestHeaders.AddAuthHeader(key);

        using var reported = await series.PostAsJsonAsync("/Library/Media/Updated", new { Updates = Array.Empty<object>() }, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, reported.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(series));

        // As a password it opens the same, and only there.
        using var asPassword = factory.CreateClient();
        asPassword.DefaultRequestHeaders.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("sonarr:" + key)));
        using var received = await asPassword.PostAsJsonAsync("/Library/Media/Webhook", new { eventType = "Test" }, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, received.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(asPassword));
        asPassword.DefaultRequestHeaders.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("sonarr:wrong")));
        using var refused = await asPassword.PostAsJsonAsync("/Library/Media/Webhook", new { eventType = "Test" }, cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);

        // Every address that asks who calls, one by one: a new one is closed to such a key unless it says otherwise.
        await using var scope = factory.Services.CreateAsyncScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var policies = scope.ServiceProvider.GetRequiredService<IAuthorizationPolicyProvider>();
        var limited = AuthorizationInfoPrincipal.CreatePrincipal(new AuthorizationInfo { LimitedTo = ApiKeyAccess.LibraryChanges }, "test");
        var nobody = new ClaimsPrincipal(new ClaimsIdentity());
        var opened = new List<string>();
        foreach (var endpoint in factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
                && await AuthorizationPolicy.CombineAsync(policies, endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()) is { } policy
                && (await authorization.AuthorizeAsync(limited, null, policy)).Succeeded
                && !(await authorization.AuthorizeAsync(nobody, null, policy)).Succeeded)
            {
                opened.Add(endpoint.RoutePattern.RawText!);
            }
        }

        Assert.Equal(["Library/Media/Updated", "Library/Media/Webhook"], opened.Order());
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/System/Info", TestContext.Current.CancellationToken);
        return response.StatusCode;
    }
}
