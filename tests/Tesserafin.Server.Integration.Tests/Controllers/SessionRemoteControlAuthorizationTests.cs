using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.Session;
using Tesserafin.Data.Enums;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Session;
using Tesserafin.Server.Integration.Tests.PlaybackCredentials;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.Controllers;

/// <summary>
/// Remote control of a session is authorized when the command is dispatched, not only when sessions
/// are listed: another user's session can be commanded, joined or re-described only by its own users,
/// an administrator, or a user holding <c>EnableRemoteControlOfOtherUsers</c>.
/// </summary>
[Collection(WebSocketUpgradeSuite.Name)]
public sealed class SessionRemoteControlAuthorizationTests
{
    private const string UnknownSessionId = "00000000000000000000000000000000";

    private readonly WebSocketUpgradeFixture _fixture;

    public SessionRemoteControlAuthorizationTests(WebSocketUpgradeFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>Every route that sends a command to a session, as (method, path suffix, body).</summary>
    /// <returns>The command routes.</returns>
    public static TheoryData<string> CommandRoutes() => new()
    {
        "Playing/Pause",
        "Playing/Seek?seekPositionTicks=600000000",
        "Playing?playCommand=PlayNow&itemIds=" + Guid.NewGuid().ToString("N"),
        "Command/VolumeUp",
        "System/DisplayMessage",
        "Command",
        "Message",
        "Viewing?itemType=Movie&itemId=" + Guid.NewGuid().ToString("N") + "&itemName=x",
    };

    [Theory]
    [MemberData(nameof(CommandRoutes))]
    public async Task Another_user_without_the_permission_cannot_command_the_session(string route)
    {
        var target = await CreateTargetAsync();
        var (_, token, device) = await CreateUserAsync(remoteControlOfOthers: false);

        using var client = _fixture.ClientFor(device, token);
        using var response = await SendCommandAsync(client, target.SessionId, route);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(target.Recorder.Messages);
    }

    [Theory]
    [MemberData(nameof(CommandRoutes))]
    public async Task A_refusal_is_indistinguishable_from_an_unknown_session(string route)
    {
        var target = await CreateTargetAsync();
        var (_, token, device) = await CreateUserAsync(remoteControlOfOthers: false);

        using var client = _fixture.ClientFor(device, token);
        using var refused = await SendCommandAsync(client, target.SessionId, route);
        using var unknown = await SendCommandAsync(client, UnknownSessionId, route);

        Assert.Equal(unknown.StatusCode, refused.StatusCode);
        var unknownBody = await unknown.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var refusedBody = await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(unknownBody.Replace(UnknownSessionId, target.SessionId, StringComparison.Ordinal), refusedBody);
    }

    [Theory]
    [MemberData(nameof(CommandRoutes))]
    public async Task The_sessions_own_user_can_command_it_from_another_device(string route)
    {
        var target = await CreateTargetAsync();
        var device = "authz-own-" + Guid.NewGuid().ToString("N")[..8];
        var token = await AuthenticateAsync(target.UserName, target.Password, device);

        using var client = _fixture.ClientFor(device, token);
        using var response = await SendCommandAsync(client, target.SessionId, route);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Single(target.Recorder.Messages);
    }

    [Theory]
    [MemberData(nameof(CommandRoutes))]
    public async Task An_administrator_can_command_another_users_session(string route)
    {
        var target = await CreateTargetAsync();

        using var client = _fixture.ClientFor(WebSocketUpgradeFixture.PrimaryDeviceId, _fixture.DurableToken);
        using var response = await SendCommandAsync(client, target.SessionId, route);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Single(target.Recorder.Messages);
    }

    [Fact]
    public async Task An_administrator_without_the_permission_can_command_another_users_session()
    {
        var target = await CreateTargetAsync();
        var (userId, token, device) = await CreateUserAsync(remoteControlOfOthers: false);
        await SetPolicyAsync(userId, administrator: true, remoteControlOfOthers: false);

        using var client = _fixture.ClientFor(device, token);
        using var response = await SendCommandAsync(client, target.SessionId, "Playing/Pause");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Single(target.Recorder.Messages);

        using var capabilities = await client.PostAsync(
            $"/Sessions/Capabilities?id={target.SessionId}&supportsMediaControl=true&playableMediaTypes=Audio",
            null,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, capabilities.StatusCode);
        Assert.Equal([MediaType.Audio], target.Session.PlayableMediaTypes);
    }

    [Fact]
    public async Task An_api_key_can_command_another_users_session()
    {
        var target = await CreateTargetAsync();
        var app = "authz-key-" + Guid.NewGuid().ToString("N")[..8];
        using var admin = _fixture.ClientFor(WebSocketUpgradeFixture.PrimaryDeviceId, _fixture.DurableToken);
        using (var created = await admin.PostAsync($"/Auth/Keys?app={app}", null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        }

        var keys = JsonNode.Parse(await admin.GetStringAsync("/Auth/Keys", TestContext.Current.CancellationToken))!;
        var key = keys["Items"]!.AsArray().Single(k => k!["AppName"]!.GetValue<string>() == app)!["AccessToken"]!.GetValue<string>();

        using var client = _fixture.ClientFor("authz-key-device", key);
        using var response = await SendCommandAsync(client, target.SessionId, "Playing/Pause");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Single(target.Recorder.Messages);
    }

    [Fact]
    public async Task The_permission_is_read_when_the_command_is_dispatched()
    {
        var target = await CreateTargetAsync();
        var (userId, token, device) = await CreateUserAsync(remoteControlOfOthers: true);
        using var client = _fixture.ClientFor(device, token);

        using (var allowed = await SendCommandAsync(client, target.SessionId, "Playing/Pause"))
        {
            Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
        }

        Assert.Single(target.Recorder.Messages);

        await SetRemoteControlOfOthersAsync(userId, false);

        using (var refused = await SendCommandAsync(client, target.SessionId, "Playing/Pause"))
        {
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        }

        Assert.Single(target.Recorder.Messages);
    }

    [Fact]
    public async Task Another_user_cannot_join_or_leave_the_session()
    {
        var target = await CreateTargetAsync();
        var (userId, token, device) = await CreateUserAsync(remoteControlOfOthers: false);
        using var client = _fixture.ClientFor(device, token);

        using (var add = await client.PostAsync($"/Sessions/{target.SessionId}/User/{userId:N}", null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, add.StatusCode);
        }

        Assert.Empty(target.Session.AdditionalUsers);

        // The owner adds that user; the other user still cannot remove anyone from it.
        var ownerDevice = "authz-own-" + Guid.NewGuid().ToString("N")[..8];
        using var owner = _fixture.ClientFor(ownerDevice, await AuthenticateAsync(target.UserName, target.Password, ownerDevice));
        using (var ownerAdd = await owner.PostAsync($"/Sessions/{target.SessionId}/User/{userId:N}", null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, ownerAdd.StatusCode);
        }

        Assert.Single(target.Session.AdditionalUsers);

        var (thirdId, thirdToken, thirdDevice) = await CreateUserAsync(remoteControlOfOthers: false);
        using var third = _fixture.ClientFor(thirdDevice, thirdToken);
        using (var remove = await third.DeleteAsync($"/Sessions/{target.SessionId}/User/{userId:N}", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, remove.StatusCode);
        }

        Assert.Single(target.Session.AdditionalUsers);
        Assert.NotEqual(thirdId, userId);

        using (var ownerRemove = await owner.DeleteAsync($"/Sessions/{target.SessionId}/User/{userId:N}", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, ownerRemove.StatusCode);
        }

        Assert.Empty(target.Session.AdditionalUsers);
    }

    [Fact]
    public async Task Another_user_cannot_rewrite_the_session_capabilities()
    {
        var target = await CreateTargetAsync();
        var (_, token, device) = await CreateUserAsync(remoteControlOfOthers: true);
        using var client = _fixture.ClientFor(device, token);

        Assert.True(target.Session.SupportsMediaControl);

        using (var response = await client.PostAsync(
            $"/Sessions/Capabilities?id={target.SessionId}&supportsMediaControl=false&playableMediaTypes=Audio",
            null,
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        Assert.True(target.Session.SupportsMediaControl);
        Assert.Equal([MediaType.Video], target.Session.PlayableMediaTypes);

        // The caller's own session, named by id or implied, is still writable.
        var own = _fixture.SessionForDevice(device)!;
        using (var ownById = await client.PostAsync(
            $"/Sessions/Capabilities?id={own.Id}&supportsMediaControl=true&playableMediaTypes=Audio",
            null,
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, ownById.StatusCode);
        }

        Assert.Equal([MediaType.Audio], _fixture.SessionForDevice(device)!.PlayableMediaTypes);
    }

    [Fact]
    public async Task Another_user_cannot_rewrite_the_full_capabilities_or_the_viewed_item()
    {
        var target = await CreateTargetAsync();
        var (_, token, device) = await CreateUserAsync(remoteControlOfOthers: true);
        using var client = _fixture.ClientFor(device, token);

        using (var full = await client.PostAsJsonAsync(
            $"/Sessions/Capabilities/Full?id={target.SessionId}",
            new { PlayableMediaTypes = new[] { "Audio" }, SupportedCommands = Array.Empty<string>(), SupportsMediaControl = false },
            JsonDefaults.Options,
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, full.StatusCode);
        }

        Assert.True(target.Session.SupportsMediaControl);
        Assert.Equal([MediaType.Video], target.Session.PlayableMediaTypes);

        var viewedBefore = target.Session.NowViewingItem;
        using (var viewing = await client.PostAsync(
            $"/Sessions/Viewing?sessionId={target.SessionId}&itemId={Guid.NewGuid():N}",
            null,
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, viewing.StatusCode);
        }

        Assert.Same(viewedBefore, target.Session.NowViewingItem);
    }

    [Fact]
    public async Task An_additional_user_can_leave_the_session()
    {
        var target = await CreateTargetAsync();
        var (userId, token, device) = await CreateUserAsync(remoteControlOfOthers: false);

        var ownerDevice = "authz-own-" + Guid.NewGuid().ToString("N")[..8];
        using var owner = _fixture.ClientFor(ownerDevice, await AuthenticateAsync(target.UserName, target.Password, ownerDevice));
        using (var add = await owner.PostAsync($"/Sessions/{target.SessionId}/User/{userId:N}", null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, add.StatusCode);
        }

        using var member = _fixture.ClientFor(device, token);
        using (var leave = await member.DeleteAsync($"/Sessions/{target.SessionId}/User/{userId:N}", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, leave.StatusCode);
        }

        Assert.Empty(target.Session.AdditionalUsers);
    }

    /// <summary>
    /// The device id and client name come from the request, so a valid token can name another user's device.
    /// That must not hand over the other user's session, or the connections attached to it.
    /// </summary>
    [Fact]
    public async Task Naming_another_users_device_does_not_take_over_its_session()
    {
        var target = await CreateTargetAsync();
        var ownerId = target.Session.UserId;
        var (_, token, _) = await CreateUserAsync(remoteControlOfOthers: false);

        using var client = _fixture.ClientFor(target.Session.DeviceId, token);
        using (var first = await SendCommandAsync(client, target.SessionId, "Playing/Pause"))
        {
            Assert.NotEqual(HttpStatusCode.NoContent, first.StatusCode);
        }

        // Any authenticated route that records activity reaches the session lookup.
        using (var activity = await client.PostAsync(
            "/Sessions/Capabilities?playableMediaTypes=Audio&supportsMediaControl=true",
            null,
            TestContext.Current.CancellationToken))
        {
            Assert.NotEqual(HttpStatusCode.InternalServerError, activity.StatusCode);
        }

        using (var second = await SendCommandAsync(client, target.SessionId, "Playing/Pause"))
        {
            Assert.NotEqual(HttpStatusCode.NoContent, second.StatusCode);
        }

        Assert.Equal(ownerId, target.Session.UserId);
        Assert.Equal([MediaType.Video], target.Session.PlayableMediaTypes);
        Assert.Empty(target.Recorder.Messages);
    }

    private static Task<HttpResponseMessage> SendCommandAsync(HttpClient client, string sessionId, string route)
    {
        var path = $"/Sessions/{sessionId}/{route}";
        HttpContent? body = route switch
        {
            "Command" => JsonContent.Create(new { Name = "VolumeDown", Arguments = new Dictionary<string, string>() }, options: JsonDefaults.Options),
            "Message" => JsonContent.Create(new { Header = "authz", Text = "authz", TimeoutMs = 1000 }, options: JsonDefaults.Options),
            _ => null
        };

        return client.PostAsync(path, body, TestContext.Current.CancellationToken);
    }

    private async Task<Target> CreateTargetAsync()
    {
        var name = "authz-target-" + Guid.NewGuid().ToString("N")[..8];
        var password = "authz-" + Guid.NewGuid().ToString("N");
        var device = "authz-target-" + Guid.NewGuid().ToString("N")[..8];
        await CreateUserAsync(name, password, remoteControlOfOthers: false);

        var token = await AuthenticateAsync(name, password, device);
        using (var client = _fixture.ClientFor(device, token))
        using (var capabilities = await client.PostAsync(
            "/Sessions/Capabilities?playableMediaTypes=Video&supportsMediaControl=true",
            null,
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, capabilities.StatusCode);
        }

        var session = _fixture.SessionForDevice(device)!;
        var recorder = new RecordingSessionController();
        session.AddController(recorder);
        return new Target(name, password, session, recorder);
    }

    private async Task<(Guid UserId, string Token, string DeviceId)> CreateUserAsync(bool remoteControlOfOthers)
    {
        var name = "authz-user-" + Guid.NewGuid().ToString("N")[..8];
        var password = "authz-" + Guid.NewGuid().ToString("N");
        var device = "authz-user-" + Guid.NewGuid().ToString("N")[..8];
        var userId = await CreateUserAsync(name, password, remoteControlOfOthers);
        return (userId, await AuthenticateAsync(name, password, device), device);
    }

    private async Task<Guid> CreateUserAsync(string name, string password, bool remoteControlOfOthers)
    {
        using var admin = _fixture.ClientFor(WebSocketUpgradeFixture.PrimaryDeviceId, _fixture.DurableToken);
        using var created = await admin.PostAsJsonAsync(
            "/Users/New",
            new { Name = name, Password = password },
            JsonDefaults.Options,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        var user = JsonNode.Parse(await created.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
        var userId = Guid.Parse(user["Id"]!.GetValue<string>());
        await SetRemoteControlOfOthersAsync(userId, remoteControlOfOthers);
        return userId;
    }

    private Task SetRemoteControlOfOthersAsync(Guid userId, bool value)
        => SetPolicyAsync(userId, administrator: false, remoteControlOfOthers: value);

    private async Task SetPolicyAsync(Guid userId, bool administrator, bool remoteControlOfOthers)
    {
        using var admin = _fixture.ClientFor(WebSocketUpgradeFixture.PrimaryDeviceId, _fixture.DurableToken);
        var user = JsonNode.Parse(await admin.GetStringAsync($"/Users/{userId:N}", TestContext.Current.CancellationToken))!;
        var policy = user["Policy"]!.AsObject();
        policy["IsAdministrator"] = administrator;
        policy["EnableRemoteControlOfOtherUsers"] = remoteControlOfOthers;

        using var content = new StringContent(policy.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        using var response = await admin.PostAsync($"/Users/{userId:N}/Policy", content, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private async Task<string> AuthenticateAsync(string name, string password, string deviceId)
    {
        using var client = _fixture.Factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/Users/AuthenticateByName");
        request.Headers.TryAddWithoutValidation(AuthHelper.AuthHeaderName, MediaBoundaryFixture.AuthorizationHeader(deviceId, null));
        request.Content = JsonContent.Create(new { Username = name, Pw = password }, options: JsonDefaults.Options);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        var document = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
        return document["AccessToken"]!.GetValue<string>();
    }

    private sealed record Target(string UserName, string Password, SessionInfo Session, RecordingSessionController Recorder)
    {
        public string SessionId => Session.Id;
    }

    private sealed class RecordingSessionController : ISessionController
    {
        private readonly ConcurrentQueue<SessionMessageType> _messages = new();

        public bool IsSessionActive => true;

        public bool SupportsMediaControl => true;

        public IReadOnlyCollection<SessionMessageType> Messages => _messages.ToArray();

        public Task SendMessage<T>(SessionMessageType name, Guid messageId, T data, CancellationToken cancellationToken)
        {
            _messages.Enqueue(name);
            return Task.CompletedTask;
        }
    }
}
