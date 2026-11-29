using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Devices;
using Tesserafin.Controller.Drawing;
using Tesserafin.Controller.Dto;
using Tesserafin.Controller.Events;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Net.PlaybackCredentials;
using Tesserafin.Controller.Session;
using Tesserafin.Controller.Sorting;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Session;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.SessionManager;

public sealed class InactiveSessionStopTests : IAsyncDisposable
{
    private const int ThresholdMinutes = 10;

    private readonly Tesserafin.Server.Core.Session.SessionManager _manager;

    public InactiveSessionStopTests()
    {
        var config = new Mock<IServerConfigurationManager>();
        config.Setup(c => c.Configuration).Returns(new ServerConfiguration { InactiveSessionThreshold = ThresholdMinutes });
        _manager = new Tesserafin.Server.Core.Session.SessionManager(
            NullLogger<Tesserafin.Server.Core.Session.SessionManager>.Instance,
            Mock.Of<IEventManager>(),
            Mock.Of<IUserDataManager>(),
            config.Object,
            Mock.Of<IItemLookupService>(),
            Mock.Of<IUserManager>(),
            Mock.Of<IMusicManager>(),
            Mock.Of<IDtoService>(),
            Mock.Of<IImageProcessor>(),
            Mock.Of<IServerApplicationHost>(),
            Mock.Of<IDeviceManager>(),
            Mock.Of<IMediaSourceManager>(),
            Mock.Of<IHostApplicationLifetime>(),
            Mock.Of<IItemQueryService>(),
            Mock.Of<IItemSortService>(),
            Mock.Of<IPlaybackCredentialService>(),
            Mock.Of<IItemPlayedStateService>(),
            Mock.Of<IStandaloneVisibilityService>(),
            Mock.Of<IItemListingServices>());
    }

    public ValueTask DisposeAsync() => _manager.DisposeAsync();

    [Fact]
    public async Task Only_a_session_paused_past_the_threshold_is_stopped()
    {
        var (_, expired) = await CreatePausedAsync("expired", ThresholdMinutes + 1);
        var (_, recent) = await CreatePausedAsync("recent", ThresholdMinutes - 1);

        await _manager.StopInactiveSessionsAsync();

        Assert.Equal(PlaystateCommand.Stop, Assert.Single(expired.Sent).Command);
        Assert.Empty(recent.Sent);
    }

    [Fact]
    public async Task A_resume_caught_halfway_at_expiry_is_not_stopped_and_does_not_fail_the_check()
    {
        var (resuming, resumingController) = await CreatePausedAsync("resuming", ThresholdMinutes + 1);
        var (_, expired) = await CreatePausedAsync("expired", ThresholdMinutes + 1);

        // What a resume has written when the timer fires between its two writes.
        resuming.LastPausedDate = null;
        Assert.True(resuming.PlayState.IsPaused);

        await _manager.StopInactiveSessionsAsync();

        Assert.Empty(resumingController.Sent);
        Assert.Single(expired.Sent);
    }

    [Fact]
    public async Task A_resume_after_selection_is_not_stopped()
    {
        // Both sessions are selected; whichever is sent first resumes the other one.
        var (first, firstController) = await CreatePausedAsync("first", ThresholdMinutes + 1);
        var (second, secondController) = await CreatePausedAsync("second", ThresholdMinutes + 1);
        firstController.OnSend = () => Resume(second);
        secondController.OnSend = () => Resume(first);

        await _manager.StopInactiveSessionsAsync();

        Assert.Single(firstController.Sent.Concat(secondController.Sent));
    }

    [Fact]
    public async Task A_resume_between_two_sends_stops_the_remaining_sends()
    {
        var (session, first) = await CreatePausedAsync("resumed", ThresholdMinutes + 1);
        var second = new RecordingController();
        session.AddController(second);
        first.OnSend = () => Resume(session);

        await _manager.StopInactiveSessionsAsync();

        Assert.Single(first.Sent);
        Assert.Empty(second.Sent);
    }

    private static void Resume(SessionInfo session)
    {
        session.LastPausedDate = null;
        session.PlayState.IsPaused = false;
    }

    private async Task<(SessionInfo Session, RecordingController Controller)> CreatePausedAsync(string device, int pausedMinutes)
    {
        var session = await _manager.LogSessionActivity("test", "1.0", device, device, "127.0.0.1", null!);
        session.NowPlayingItem = new BaseItemDto();
        session.PlayState.IsPaused = true;
        session.LastPausedDate = DateTime.UtcNow.AddMinutes(-pausedMinutes);
        var controller = new RecordingController();
        session.AddController(controller);
        return (session, controller);
    }

    private sealed class RecordingController : ISessionController
    {
        public bool IsSessionActive => true;

        public bool SupportsMediaControl => true;

        public List<PlaystateRequest> Sent { get; } = [];

        public Action? OnSend { get; set; }

        public Task SendMessage<T>(SessionMessageType name, Guid messageId, T data, CancellationToken cancellationToken)
        {
            Sent.Add(Assert.IsType<PlaystateRequest>(data));
            OnSend?.Invoke();
            return Task.CompletedTask;
        }
    }
}
