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
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Common.Extensions;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Net.PlaybackCredentials;
using Tesserafin.Controller.Session;
using Tesserafin.Data;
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

    private ISessionManager Manager => _fixture.Factory.Services.GetRequiredService<ISessionManager>();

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
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task Naming_another_users_device_does_not_take_over_its_session()
    {
        var target = await CreateTargetAsync();
        var ownerId = target.Session.UserId;
        var (_, token, _) = await CreateUserAsync(remoteControlOfOthers: false);

        using var client = _fixture.ClientFor(target.Session.DeviceId, token);
        using (var first = await SendCommandAsync(client, target.SessionId, "Playing/Pause"))
        {
            Assert.Equal(HttpStatusCode.NotFound, first.StatusCode);
        }

        // Any authenticated route that records activity reaches the session lookup.
        using (var activity = await client.PostAsync(
            "/Sessions/Capabilities?playableMediaTypes=Audio&supportsMediaControl=true",
            null,
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, activity.StatusCode);
        }

        using (var second = await SendCommandAsync(client, target.SessionId, "Playing/Pause"))
        {
            Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
        }

        Assert.Equal(ownerId, target.Session.UserId);
        Assert.Equal([MediaType.Video], target.Session.PlayableMediaTypes);
        Assert.Empty(target.Recorder.Messages);
    }

    /// <summary>
    /// Binding the header to the token would not be enough: a user can sign in naming another user's device.
    /// Signing out there must not end the other user's session either.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task Signing_in_on_another_users_device_id_does_not_reach_its_session()
    {
        var target = await CreateTargetAsync();
        var ownerId = target.Session.UserId;
        var name = "authz-same-device-" + Guid.NewGuid().ToString("N")[..8];
        var password = "authz-" + Guid.NewGuid().ToString("N");
        await CreateUserAsync(name, password, remoteControlOfOthers: false);
        var token = await AuthenticateAsync(name, password, target.Session.DeviceId);

        using var client = _fixture.ClientFor(target.Session.DeviceId, token);
        using (var response = await SendCommandAsync(client, target.SessionId, "Playing/Pause"))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using (var logout = await client.PostAsync("/Sessions/Logout", null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        }

        Assert.Equal(ownerId, target.Session.UserId);
        Assert.Empty(target.Recorder.Messages);
        Assert.Contains(Manager.Sessions, session => ReferenceEquals(session, target.Session));
    }

    [Theory]
    [MemberData(nameof(CommandRoutes))]
    public async Task Access_lost_while_the_request_is_processed_refuses_the_command(string route)
    {
        var target = await CreateTargetAsync();
        var (userId, token, device) = await CreateUserAsync(remoteControlOfOthers: false);
        target.Session.AdditionalUsers = [new SessionUserInfo { UserId = userId, UserName = "member" }];

        // The caller is a member when the request starts, and is removed while its own session is resolved.
        using var client = _fixture.ClientFor(device, token);
        using var response = await WhenCallerIsResolvedAsync(
            device,
            () => target.Session.AdditionalUsers = [],
            () => SendCommandAsync(client, target.SessionId, route));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(target.Recorder.Messages);
    }

    [Theory]
    [MemberData(nameof(CommandRoutes))]
    public async Task A_target_that_appears_while_the_request_is_processed_is_still_authorized(string route)
    {
        var target = await CreateTargetAsync();
        var ended = target.Session;
        var owner = _fixture.Factory.Services.GetRequiredService<IUserManager>().GetUserById(ended.UserId);
        Assert.NotNull(owner);
        await Manager.ReportSessionEnded(ended.Id);
        Assert.DoesNotContain(Manager.Sessions, session => session.Id == ended.Id);

        var (_, token, device) = await CreateUserAsync(remoteControlOfOthers: false);
        var recorder = new RecordingSessionController();
        SessionInfo? replacement = null;
        using var client = _fixture.ClientFor(device, token);
        using var response = await WhenCallerIsResolvedAsync(
            device,
            () =>
            {
                replacement = Manager.LogSessionActivity(ended.Client, ended.ApplicationVersion, ended.DeviceId, ended.DeviceName, "127.0.0.1", owner)
                    .GetAwaiter().GetResult();
                replacement.AddController(recorder);
            },
            () => SendCommandAsync(client, ended.Id, route));

        Assert.Equal(ended.Id, replacement?.Id);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(recorder.Messages);
    }

    [Fact]
    public async Task Access_lost_between_two_sends_stops_the_command()
    {
        var target = await CreateTargetAsync();
        var (userId, token, device) = await CreateUserAsync(remoteControlOfOthers: false);
        target.Session.AdditionalUsers = [new SessionUserInfo { UserId = userId, UserName = "member" }];
        target.Recorder.OnMessage = () => target.Session.AdditionalUsers = [];
        var second = new RecordingSessionController();
        target.Session.AddController(second);

        using var client = _fixture.ClientFor(device, token);
        using var response = await SendCommandAsync(client, target.SessionId, "Playing/Pause");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Single(target.Recorder.Messages);
        Assert.Empty(second.Messages);
    }

    /// <summary>
    /// Disabling an account is a change of rights like any other: a command already being processed for it
    /// stops at the next send, even for one of the session's own users.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task Disabling_the_caller_between_two_sends_stops_the_command()
    {
        var target = await CreateTargetAsync();
        var (userId, token, device) = await CreateUserAsync(remoteControlOfOthers: false);
        target.Session.AdditionalUsers = [new SessionUserInfo { UserId = userId, UserName = "member" }];
        target.Recorder.OnMessage = () => SetDisabledAsync(userId, true).GetAwaiter().GetResult();
        var second = new RecordingSessionController();
        target.Session.AddController(second);

        using var client = _fixture.ClientFor(device, token);
        using var response = await SendCommandAsync(client, target.SessionId, "Playing/Pause");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Single(target.Recorder.Messages);
        Assert.Empty(second.Messages);
    }

    /// <summary>
    /// A disabled account controls and changes nothing, whatever it holds: its own session, membership,
    /// administrator rights or the remote-control permission. Its sign-in is refused, so this is asserted
    /// at the session manager, which is where a command already being processed is decided.
    /// </summary>
    /// <param name="administrator">Whether the disabled caller is an administrator.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_disabled_caller_can_neither_command_nor_change_a_session(bool administrator)
    {
        var target = await CreateTargetAsync();
        var (userId, _, _) = await CreateUserAsync(remoteControlOfOthers: true);
        await SetPolicyAsync(userId, administrator, remoteControlOfOthers: true);
        target.Session.AdditionalUsers = [new SessionUserInfo { UserId = userId, UserName = "member" }];
        await SetDisabledAsync(userId, true);
        var caller = new SessionCaller(userId, IsApiKey: false);
        var cancellationToken = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ResourceNotFoundException>(
            () => Manager.SendPlaystateCommand(caller, target.SessionId, new PlaystateRequest { Command = PlaystateCommand.Pause }, cancellationToken));
        await Assert.ThrowsAsync<ResourceNotFoundException>(
            () => Manager.SendGeneralCommand(caller, target.SessionId, new GeneralCommand { Name = GeneralCommandType.VolumeUp }, cancellationToken));
        Assert.Throws<ResourceNotFoundException>(
            () => Manager.ReportCapabilities(caller, target.SessionId, new ClientCapabilities { PlayableMediaTypes = [MediaType.Audio] }));
        Assert.Throws<ResourceNotFoundException>(() => Manager.AddAdditionalUser(caller, target.SessionId, Guid.NewGuid()));
        Assert.Empty(target.Recorder.Messages);
        Assert.Equal([MediaType.Video], target.Session.PlayableMediaTypes);

        // Re-enabled, the same caller is accepted again: the refusal came from the disabled state alone.
        await SetDisabledAsync(userId, false);
        await Manager.SendPlaystateCommand(caller, target.SessionId, new PlaystateRequest { Command = PlaystateCommand.Pause }, cancellationToken);
        Assert.Single(target.Recorder.Messages);
    }

    /// <summary>
    /// Leaving a session is the one change an additional user may make on its own; a disabled one may not.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task A_disabled_additional_user_cannot_remove_itself_or_others()
    {
        var target = await CreateTargetAsync();
        var (userId, _, _) = await CreateUserAsync(remoteControlOfOthers: false);
        var otherMember = Guid.NewGuid();
        target.Session.AdditionalUsers =
        [
            new SessionUserInfo { UserId = userId, UserName = "member" },
            new SessionUserInfo { UserId = otherMember, UserName = "other" },
        ];
        await SetDisabledAsync(userId, true);
        var caller = new SessionCaller(userId, IsApiKey: false);

        Assert.Throws<ResourceNotFoundException>(() => Manager.RemoveAdditionalUser(caller, target.SessionId, userId));
        Assert.Throws<ResourceNotFoundException>(() => Manager.RemoveAdditionalUser(caller, target.SessionId, otherMember));
        Assert.Equal(2, target.Session.AdditionalUsers.Count);

        await SetDisabledAsync(userId, false);
        Manager.RemoveAdditionalUser(caller, target.SessionId, userId);
        Assert.Equal([otherMember], target.Session.AdditionalUsers.Select(u => u.UserId));
    }

    /// <summary>An API key is not an account, so no account state applies to it.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task An_api_key_caller_still_commands_and_changes_a_session()
    {
        var target = await CreateTargetAsync();
        var caller = new SessionCaller(Guid.Empty, IsApiKey: true);

        await Manager.SendPlaystateCommand(caller, target.SessionId, new PlaystateRequest { Command = PlaystateCommand.Pause }, TestContext.Current.CancellationToken);
        Manager.ReportCapabilities(caller, target.SessionId, new ClientCapabilities { PlayableMediaTypes = [MediaType.Audio], SupportsMediaControl = true });

        Assert.Single(target.Recorder.Messages);
        Assert.Equal([MediaType.Audio], target.Session.PlayableMediaTypes);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task A_session_without_a_user_follows_the_shared_device_permission(bool sharedDeviceControl, bool remoteControlOfOthers)
    {
        var sharedDevice = "authz-shared-" + Guid.NewGuid().ToString("N")[..8];
        var shared = await Manager.LogSessionActivity("authz", "1.0", sharedDevice, "Shared device", "127.0.0.1", null);
        var recorder = new RecordingSessionController();
        shared.AddController(recorder);
        var (userId, token, device) = await CreateUserAsync(remoteControlOfOthers);
        await SetPolicyAsync(userId, administrator: false, remoteControlOfOthers, sharedDeviceControl);

        using var client = _fixture.ClientFor(device, token);
        using var response = await SendCommandAsync(client, shared.Id, "Playing/Pause");

        Assert.Equal(sharedDeviceControl ? HttpStatusCode.NoContent : HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(sharedDeviceControl ? 1 : 0, recorder.Messages.Count);
    }

    /// <summary>
    /// The device restriction is part of who may control a session. Naming a forbidden device in a request
    /// must not rewrite what the server knows about that device and lift the restriction.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task Naming_a_forbidden_device_does_not_make_it_accessible()
    {
        var target = await CreateTargetAsync();
        var forbidden = target.Session.DeviceId;
        var name = "authz-restricted-" + Guid.NewGuid().ToString("N")[..8];
        var password = "authz-" + Guid.NewGuid().ToString("N");
        var device = "authz-allowed-" + Guid.NewGuid().ToString("N")[..8];
        var userId = await CreateUserAsync(name, password, remoteControlOfOthers: true);
        var token = await AuthenticateAsync(name, password, device);
        await SetPolicyAsync(userId, administrator: false, remoteControlOfOthers: true, enabledDevices: [device]);

        using var client = _fixture.ClientFor(device, token);
        using (var before = await SendCommandAsync(client, target.SessionId, "Playing/Pause"))
        {
            Assert.Equal(HttpStatusCode.NotFound, before.StatusCode);
        }

        Assert.False(await CanSignInAsync(name, password, forbidden));

        using var naming = _fixture.ClientFor(forbidden, token);
        using (var capabilities = await naming.PostAsync(
            "/Sessions/Capabilities?playableMediaTypes=Audio&supportsMediaControl=true&supportsPersistentIdentifier=false",
            null,
            TestContext.Current.CancellationToken))
        {
            Assert.NotEqual(HttpStatusCode.InternalServerError, capabilities.StatusCode);
        }

        // Nor can another, unrestricted user lift it by signing in there.
        var otherName = "authz-unrestricted-" + Guid.NewGuid().ToString("N")[..8];
        var otherPassword = "authz-" + Guid.NewGuid().ToString("N");
        await CreateUserAsync(otherName, otherPassword, remoteControlOfOthers: false);
        using (var other = _fixture.ClientFor(forbidden, await AuthenticateAsync(otherName, otherPassword, forbidden)))
        using (var capabilities = await other.PostAsync(
            "/Sessions/Capabilities?playableMediaTypes=Audio&supportsMediaControl=true&supportsPersistentIdentifier=false",
            null,
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, capabilities.StatusCode);
        }

        using (var after = await SendCommandAsync(client, target.SessionId, "Playing/Pause"))
        {
            Assert.Equal(HttpStatusCode.NotFound, after.StatusCode);
        }

        Assert.Empty(target.Recorder.Messages);
        Assert.False(await CanSignInAsync(name, password, forbidden));
    }

    /// <summary>Signing out on a device id ends what that user held there, not another user's active playback.</summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task Signing_out_on_another_users_device_id_keeps_its_active_playback()
    {
        var target = await CreateTargetAsync();
        var credentials = _fixture.Service<IPlaybackCredentialService>();
        var itemId = Guid.NewGuid();
        var demand = new PlaybackCapabilityDemand(PlaybackCapabilityScope.Media, itemId, null);
        PlaybackCapabilityGrant Mint(Guid userId, string sessionId) => credentials.MintCapability(
            new PlaybackCapabilityRequest(userId, sessionId, target.Session.DeviceId, Guid.NewGuid().ToString("N"), itemId, null, [PlaybackCapabilityScope.Media]));

        var name = "authz-same-device-" + Guid.NewGuid().ToString("N")[..8];
        var password = "authz-" + Guid.NewGuid().ToString("N");
        var userId = await CreateUserAsync(name, password, remoteControlOfOthers: false);
        var token = await AuthenticateAsync(name, password, target.Session.DeviceId);
        var own = Assert.Single(Manager.Sessions, session => session.UserId.Equals(userId));
        var ownPlayback = Mint(userId, own.Id);
        var targetPlayback = Mint(target.Session.UserId, target.SessionId);
        Assert.True(credentials.ValidateCapability(targetPlayback.Value, demand).IsValid);

        using var client = _fixture.ClientFor(target.Session.DeviceId, token);
        using (var logout = await client.PostAsync("/Sessions/Logout", null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        }

        Assert.False(credentials.ValidateCapability(ownPlayback.Value, demand).IsValid);
        Assert.True(credentials.ValidateCapability(targetPlayback.Value, demand).IsValid);
    }

    /// <summary>Runs a change once, when the request first records activity on the caller's own session.</summary>
    private async Task<HttpResponseMessage> WhenCallerIsResolvedAsync(string callerDevice, Action change, Func<Task<HttpResponseMessage>> send)
    {
        var changed = 0;
        void OnActivity(object? sender, SessionEventArgs e)
        {
            if (e.SessionInfo.DeviceId == callerDevice && Interlocked.Exchange(ref changed, 1) == 0)
            {
                change();
            }
        }

        // Signing in already created this session; without it, the request records activity again.
        foreach (var session in Manager.Sessions.Where(session => session.DeviceId == callerDevice).ToList())
        {
            await Manager.ReportSessionEnded(session.Id);
        }

        Manager.SessionActivity += OnActivity;
        try
        {
            var response = await send();
            Assert.Equal(1, changed);
            return response;
        }
        finally
        {
            Manager.SessionActivity -= OnActivity;
        }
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

    private async Task SetDisabledAsync(Guid userId, bool disabled)
    {
        var userManager = _fixture.Factory.Services.GetRequiredService<IUserManager>();
        var user = userManager.GetUserById(userId)!;
        user.SetPermission(PermissionKind.IsDisabled, disabled);
        await userManager.UpdateUserAsync(user);
    }

    private Task SetRemoteControlOfOthersAsync(Guid userId, bool value)
        => SetPolicyAsync(userId, administrator: false, remoteControlOfOthers: value);

    private async Task SetPolicyAsync(Guid userId, bool administrator, bool remoteControlOfOthers, bool? sharedDeviceControl = null, string[]? enabledDevices = null)
    {
        using var admin = _fixture.ClientFor(WebSocketUpgradeFixture.PrimaryDeviceId, _fixture.DurableToken);
        var user = JsonNode.Parse(await admin.GetStringAsync($"/Users/{userId:N}", TestContext.Current.CancellationToken))!;
        var policy = user["Policy"]!.AsObject();
        policy["IsAdministrator"] = administrator;
        policy["EnableRemoteControlOfOtherUsers"] = remoteControlOfOthers;
        if (sharedDeviceControl is { } shared)
        {
            policy["EnableSharedDeviceControl"] = shared;
        }

        if (enabledDevices is not null)
        {
            policy["EnableAllDevices"] = false;
            policy["EnabledDevices"] = new JsonArray([.. enabledDevices.Select(id => JsonValue.Create(id))]);
        }

        using var content = new StringContent(policy.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        using var response = await admin.PostAsync($"/Users/{userId:N}/Policy", content, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private async Task<string> AuthenticateAsync(string name, string password, string deviceId)
    {
        using var response = await SignInAsync(name, password, deviceId);
        response.EnsureSuccessStatusCode();
        var document = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
        return document["AccessToken"]!.GetValue<string>();
    }

    private async Task<bool> CanSignInAsync(string name, string password, string deviceId)
    {
        using var response = await SignInAsync(name, password, deviceId);
        return response.IsSuccessStatusCode;
    }

    private async Task<HttpResponseMessage> SignInAsync(string name, string password, string deviceId)
    {
        using var client = _fixture.Factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/Users/AuthenticateByName");
        request.Headers.TryAddWithoutValidation(AuthHelper.AuthHeaderName, MediaBoundaryFixture.AuthorizationHeader(deviceId, null));
        request.Content = JsonContent.Create(new { Username = name, Pw = password }, options: JsonDefaults.Options);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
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

        public Action? OnMessage { get; set; }

        public IReadOnlyCollection<SessionMessageType> Messages => _messages.ToArray();

        public Task SendMessage<T>(SessionMessageType name, Guid messageId, T data, CancellationToken cancellationToken)
        {
            // The server also broadcasts notifications such as LibraryChanged; only remote commands count here.
            if (name is SessionMessageType.Play or SessionMessageType.Playstate or SessionMessageType.GeneralCommand)
            {
                _messages.Enqueue(name);
                OnMessage?.Invoke();
            }

            return Task.CompletedTask;
        }
    }
}
