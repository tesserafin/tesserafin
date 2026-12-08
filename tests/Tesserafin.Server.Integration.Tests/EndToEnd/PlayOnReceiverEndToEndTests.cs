using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Api.Models.StartupDtos;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Session.PlayOn;
using Tesserafin.Server.Integration.Tests.PlaybackCredentials;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.EndToEnd;

/// <summary>
/// RFC-0009 §10.3 on a real server: a WebSocket receiver registers, two controllers of the same user race on one
/// revision, a second user is refused without effect, and a re-registration retires the old reference.
/// </summary>
public sealed class PlayOnReceiverEndToEndTests : IAsyncDisposable
{
    private const string BobPassword = "play-on-bob";

    private readonly TesserafinApplicationFactory _factory = new();
    private readonly ConcurrentQueue<string> _receiverMessages = new();

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact(Timeout = 120_000)]
    public async Task StaleCommandGuard_AdmitsOnePerRevision_RefusesOtherUsers_AndRetiresSupersededReferences()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (adminName, adminPassword) = await CompleteStartupAsync(cancellationToken);
        var receiverToken = await SignInAsync(adminName, adminPassword, "play-on-tv", cancellationToken);
        var phoneToken = await SignInAsync(adminName, adminPassword, "play-on-phone", cancellationToken);
        var tabletToken = await SignInAsync(adminName, adminPassword, "play-on-tablet", cancellationToken);

        using var receiver = ClientFor("play-on-tv", receiverToken);
        using var phone = ClientFor("play-on-phone", phoneToken);
        using var tablet = ClientFor("play-on-tablet", tabletToken);

        using (var created = await phone.PostAsJsonAsync("/Users/New", new { Name = "bob", Password = BobPassword }, JsonDefaults.Options, cancellationToken))
        {
            created.EnsureSuccessStatusCode();
        }

        var bobToken = await SignInAsync("bob", BobPassword, "play-on-bob-phone", cancellationToken);
        using var bobPhone = ClientFor("play-on-bob-phone", bobToken);

        // A receiver that has not declared media control cannot register.
        using (var refused = await receiver.PostAsync("/PlayOn/Receivers", null, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        }

        // Not disposed here: the server owns the connection and closes it when the factory shuts down.
        await ConnectReceiverAsync(receiverToken, cancellationToken);
        await DeclareCapabilitiesAsync(receiver, cancellationToken);
        var registration = await RegisterAsync(receiver, cancellationToken);
        Assert.Equal(PlayOnReceiverState.Idle, registration.State);

        // Discovery is scoped to the user.
        Assert.Contains(await ListAsync(phone, cancellationToken), r => r.Reference == registration.Reference);
        Assert.Empty(await ListAsync(bobPhone, cancellationToken));

        // Two controllers race to start from idle on the same revision: exactly one is admitted.
        var play = Play(registration.Revision);
        var raced = await Task.WhenAll(
            SendAsync(phone, registration.Reference, play, cancellationToken),
            SendAsync(tablet, registration.Reference, play, cancellationToken));
        Assert.Single(raced, s => s == HttpStatusCode.Accepted);
        Assert.Single(raced, s => s == HttpStatusCode.Conflict);

        // The receiver reports its own play session; the remote session follows it.
        await ReportStartAsync(receiver, "play-on-ps-1", cancellationToken);
        var active = await WaitForAsync(phone, registration.Reference, r => r.State == PlayOnReceiverState.Active, cancellationToken);
        Assert.Equal("play-on-ps-1", active.PlaySessionId);

        // A second user is refused with a typed error, and nothing changes or reaches the receiver.
        var messagesBefore = _receiverMessages.Count;
        using (var bobStop = await PostCommandAsync(bobPhone, registration.Reference, Command(PlayOnCommandKind.Stop, active.Revision, active.PlaySessionId), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, bobStop.StatusCode);
            Assert.Contains("Refused", await bobStop.Content.ReadAsStringAsync(cancellationToken), StringComparison.Ordinal);
        }

        var afterRefusal = await ReadAsync(phone, registration.Reference, cancellationToken);
        Assert.Equal(active.Revision, afterRefusal.Revision);
        Assert.Equal(PlayOnReceiverState.Active, afterRefusal.State);

        // Two controllers race to pause the same play session: one is admitted and delivered.
        var pause = Command(PlayOnCommandKind.Pause, active.Revision, active.PlaySessionId);
        var pauses = await Task.WhenAll(
            SendAsync(phone, registration.Reference, pause, cancellationToken),
            SendAsync(tablet, registration.Reference, pause, cancellationToken));
        Assert.Single(pauses, s => s == HttpStatusCode.Accepted);
        Assert.Single(pauses, s => s == HttpStatusCode.Conflict);
        await WaitUntilAsync(() => _receiverMessages.Skip(messagesBefore).Any(m => m.Contains("\"Playstate\"", StringComparison.Ordinal) && m.Contains("Pause", StringComparison.Ordinal)), cancellationToken);
        Assert.Single(_receiverMessages.Skip(messagesBefore), m => m.Contains("\"Playstate\"", StringComparison.Ordinal));

        // Re-registering retires the old reference, even for the same play session.
        var fresh = await RegisterAsync(receiver, cancellationToken);
        Assert.NotEqual(registration.Reference, fresh.Reference);
        var current = await ReadAsync(phone, fresh.Reference, cancellationToken);
        using (var superseded = await PostCommandAsync(phone, registration.Reference, Command(PlayOnCommandKind.Stop, current.Revision, "play-on-ps-1"), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, superseded.StatusCode);
        }
    }

    private static PlayOnCommandRequest Play(long revision)
        => new() { ExpectedRevision = revision, Command = new PlayOnCommand { Kind = PlayOnCommandKind.Play, ItemIds = [Guid.NewGuid()] } };

    private static PlayOnCommandRequest Command(PlayOnCommandKind kind, long revision, string? playSessionId)
        => new() { ExpectedRevision = revision, ExpectedPlaySessionId = playSessionId, Command = new PlayOnCommand { Kind = kind } };

    private static async Task<HttpStatusCode> SendAsync(HttpClient client, string reference, PlayOnCommandRequest request, CancellationToken cancellationToken)
    {
        using var response = await PostCommandAsync(client, reference, request, cancellationToken);
        return response.StatusCode;
    }

    private static Task<HttpResponseMessage> PostCommandAsync(HttpClient client, string reference, PlayOnCommandRequest request, CancellationToken cancellationToken)
        => client.PostAsJsonAsync($"/PlayOn/Receivers/{reference}/Commands", request, JsonDefaults.Options, cancellationToken);

    private static async Task<PlayOnReceiverDto> RegisterAsync(HttpClient receiver, CancellationToken cancellationToken)
    {
        using var response = await receiver.PostAsync("/PlayOn/Receivers", null, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PlayOnReceiverDto>(JsonDefaults.Options, cancellationToken))!;
    }

    private static async Task<PlayOnReceiverDto> ReadAsync(HttpClient client, string reference, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync($"/PlayOn/Receivers/{reference}", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PlayOnReceiverDto>(JsonDefaults.Options, cancellationToken))!;
    }

    private static async Task<PlayOnReceiverDto[]> ListAsync(HttpClient client, CancellationToken cancellationToken)
        => (await client.GetFromJsonAsync<PlayOnReceiverDto[]>("/PlayOn/Receivers", JsonDefaults.Options, cancellationToken))!;

    private static async Task<PlayOnReceiverDto> WaitForAsync(HttpClient client, string reference, Func<PlayOnReceiverDto, bool> condition, CancellationToken cancellationToken)
    {
        PlayOnReceiverDto state = await ReadAsync(client, reference, cancellationToken);
        for (var i = 0; i < 100 && !condition(state); i++)
        {
            await Task.Delay(50, cancellationToken);
            state = await ReadAsync(client, reference, cancellationToken);
        }

        Assert.True(condition(state), $"Receiver state never matched; last state {state.State} at revision {state.Revision}.");
        return state;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(50, cancellationToken);
        }

        Assert.True(condition(), "The admitted command never reached the receiver WebSocket.");
    }

    private static async Task DeclareCapabilitiesAsync(HttpClient receiver, CancellationToken cancellationToken)
    {
        using var response = await receiver.PostAsJsonAsync(
            "/Sessions/Capabilities/Full",
            new { PlayableMediaTypes = new[] { "Video", "Audio" }, SupportedCommands = Array.Empty<string>(), SupportsMediaControl = true },
            JsonDefaults.Options,
            cancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task ReportStartAsync(HttpClient receiver, string playSessionId, CancellationToken cancellationToken)
    {
        using var response = await receiver.PostAsJsonAsync(
            "/Sessions/Playing",
            new { PlaySessionId = playSessionId, CanSeek = true, IsPaused = false, PositionTicks = 0L },
            JsonDefaults.Options,
            cancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private HttpClient ClientFor(string deviceId, string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation(AuthHelper.AuthHeaderName, MediaBoundaryFixture.AuthorizationHeader(deviceId, token));
        return client;
    }

    private async Task<(string Name, string Password)> CompleteStartupAsync(CancellationToken cancellationToken)
    {
        using var client = _factory.CreateClient();
        var user = (await client.GetFromJsonAsync<StartupUserDto>("/Startup/User", JsonDefaults.Options, cancellationToken))!;
        using var complete = await client.PostAsync("/Startup/Complete", null, cancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, complete.StatusCode);
        return (user.Name!, user.Password ?? string.Empty);
    }

    private async Task<string> SignInAsync(string name, string password, string deviceId, CancellationToken cancellationToken)
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/Users/AuthenticateByName");
        request.Headers.TryAddWithoutValidation(AuthHelper.AuthHeaderName, MediaBoundaryFixture.AuthorizationHeader(deviceId, null));
        request.Content = JsonContent.Create(new { Username = name, Pw = password }, options: JsonDefaults.Options);
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return document.RootElement.GetProperty("AccessToken").GetString()!;
    }

    private async Task ConnectReceiverAsync(string token, CancellationToken cancellationToken)
    {
        var client = _factory.Server.CreateWebSocketClient();
        client.ConfigureRequest = request =>
            request.Headers.Authorization = MediaBoundaryFixture.AuthorizationHeader("play-on-tv", token);
        var socket = await client.ConnectAsync(new UriBuilder(_factory.Server.BaseAddress) { Scheme = "ws", Path = "websocket" }.Uri, cancellationToken);
        _ = ReceiveAsync(socket, cancellationToken);
    }

    private async Task ReceiveAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                var message = new StringBuilder();
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(buffer, cancellationToken);
                    message.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                }
                while (!result.EndOfMessage);

                _receiverMessages.Enqueue(message.ToString());
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
            // The test ended or the server closed the socket.
        }
    }
}
