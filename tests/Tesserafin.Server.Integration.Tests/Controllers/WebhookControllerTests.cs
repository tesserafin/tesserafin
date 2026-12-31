using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Session;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Session;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.Controllers;

/// <summary>
/// An administrator says which application to tell, and gets the key of its messages once.
/// </summary>
public sealed class WebhookControllerTests(TesserafinApplicationFactory factory) : IClassFixture<TesserafinApplicationFactory>
{
    [Fact]
    public async Task AnApplication_IsAddedTriedAndRemoved()
    {
        var cancellation = TestContext.Current.CancellationToken;
        using var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(admin));

        // The application, on an address of its own.
        var received = new TaskCompletionSource<(string? Signature, string Path, JsonElement Body)>();
        var messages = Channel.CreateUnbounded<JsonElement>();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var application = builder.Build();
        application.MapPost("/hook/{id}", async (HttpRequest request) =>
        {
            var body = await JsonSerializer.DeserializeAsync<JsonElement>(request.Body, cancellationToken: cancellation);
            received.TrySetResult((request.Headers["webhook-signature"], request.Path, body));
            messages.Writer.TryWrite(body);
            return Results.Accepted();
        });
        await application.StartAsync(cancellation);

        foreach (var address in new[] { "homeassistant:8123", "ftp://application.test/", "/etc/passwd", "http://name:password@application.test/" })
        {
            using var refused = await admin.PostAsJsonAsync("/Webhooks", new { Name = "Lights", Url = address }, cancellation);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        using var created = await admin.PostAsJsonAsync("/Webhooks", new { Name = "Lights", Url = string.Join(',', application.Urls) + "/hook/1" }, cancellation);
        created.EnsureSuccessStatusCode();
        var webhook = await created.Content.ReadFromJsonAsync<JsonElement>(cancellation);
        var secret = webhook.GetProperty("Secret").GetString();
        Assert.StartsWith("whsec_", secret, StringComparison.Ordinal);
        Assert.DoesNotContain(secret!, await admin.GetStringAsync("/Webhooks", cancellation), StringComparison.Ordinal);

        var id = webhook.GetProperty("Id").GetString();
        using var tried = await admin.PostAsync($"/Webhooks/{id}/Test", null, cancellation);
        var delivery = await tried.Content.ReadFromJsonAsync<JsonElement>(cancellation);
        Assert.True(delivery.GetProperty("Succeeded").GetBoolean());
        Assert.Equal(202, delivery.GetProperty("StatusCode").GetInt32());
        var (signature, path, body) = await received.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellation);
        Assert.StartsWith("v1,", signature, StringComparison.Ordinal);
        Assert.Equal("/hook/1", path);
        Assert.Equal("webhook.test", body.GetProperty("type").GetString());

        // The tab is closed in the middle of the film: no player says that it stopped.
        var sessions = factory.Services.GetRequiredService<ISessionManager>();
        var session = Assert.Single(sessions.Sessions);
        await sessions.OnPlaybackStart(new PlaybackStartInfo { SessionId = session.Id, Item = new BaseItemDto { Type = BaseItemKind.Movie, Name = "Film" } });
        await sessions.CloseIfNeededAsync(session);
        foreach (var type in new[] { "webhook.test", "playback.started", "playback.stopped" })
        {
            var message = await messages.Reader.ReadAsync(cancellation).AsTask().WaitAsync(TimeSpan.FromSeconds(10), cancellation);
            Assert.Equal(type, message.GetProperty("type").GetString());
        }

        // An address tells who to play tricks on: a viewer sees none.
        using var user = await admin.PostAsJsonAsync("/Users/New", new { Name = "viewer", Password = "viewer-password" }, cancellation);
        user.EnsureSuccessStatusCode();
        using var viewer = factory.CreateClient();
        using var signIn = new HttpRequestMessage(HttpMethod.Post, "/Users/AuthenticateByName") { Content = JsonContent.Create(new { Username = "viewer", Pw = "viewer-password" }) };
        signIn.Headers.TryAddWithoutValidation(AuthHelper.AuthHeaderName, AuthHelper.DummyAuthHeader);
        using var signedIn = await viewer.SendAsync(signIn, cancellation);
        viewer.DefaultRequestHeaders.AddAuthHeader((await signedIn.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("AccessToken").GetString()!);
        using var hidden = await viewer.GetAsync("/Webhooks", cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, hidden.StatusCode);

        using var removed = await admin.DeleteAsync($"/Webhooks/{id}", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        using var again = await admin.DeleteAsync($"/Webhooks/{id}", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        Assert.Equal("[]", await admin.GetStringAsync("/Webhooks", cancellation));
    }
}
