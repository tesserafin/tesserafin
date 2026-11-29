using System;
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
using Tesserafin.Data.Entities;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Session;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.SessionManager;

public sealed class SharedDeviceTranscodingInfoTests : IAsyncDisposable
{
    private const string Device = "shared-device";

    private readonly Tesserafin.Server.Core.Session.SessionManager _manager;
    private readonly User _alice = new("alice", "default", "default");
    private readonly User _bob = new("bob", "default", "default");

    public SharedDeviceTranscodingInfoTests()
    {
        var users = new Mock<IUserManager>();
        users.Setup(u => u.GetUserById(_alice.Id)).Returns(_alice);
        users.Setup(u => u.GetUserById(_bob.Id)).Returns(_bob);
        _manager = new Tesserafin.Server.Core.Session.SessionManager(
            NullLogger<Tesserafin.Server.Core.Session.SessionManager>.Instance,
            Mock.Of<IEventManager>(),
            Mock.Of<IUserDataManager>(),
            Mock.Of<IServerConfigurationManager>(c => c.Configuration == new ServerConfiguration()),
            Mock.Of<IItemLookupService>(),
            users.Object,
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Each_user_gets_their_own_info_and_clearing_one_keeps_the_other(bool aliceIsMostRecent)
    {
        var (alice, bob) = await CreateSessionsAsync(aliceIsMostRecent);
        var (aliceInfo, bobInfo) = Report();

        Assert.Same(aliceInfo, _manager.ToSessionInfoDto(alice).TranscodingInfo);
        Assert.Same(bobInfo, _manager.ToSessionInfoDto(bob).TranscodingInfo);

        _manager.ClearTranscodingInfo(_alice.Id, Device);

        Assert.Null(_manager.ToSessionInfoDto(alice).TranscodingInfo);
        Assert.Same(bobInfo, _manager.ToSessionInfoDto(bob).TranscodingInfo);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stopping_one_users_playback_clears_only_their_info(bool aliceIsMostRecent)
    {
        var (alice, bob) = await CreateSessionsAsync(aliceIsMostRecent);
        var (_, bobInfo) = Report();

        await _manager.OnPlaybackStopped(new PlaybackStopInfo { SessionId = alice.Id });

        Assert.Null(alice.TranscodingInfo);
        Assert.Same(bobInfo, bob.TranscodingInfo);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Playing_directly_clears_only_that_users_info(bool start, bool aliceIsMostRecent)
    {
        var (alice, bob) = await CreateSessionsAsync(aliceIsMostRecent);
        var (_, bobInfo) = Report();

        if (start)
        {
            await _manager.OnPlaybackStart(new PlaybackStartInfo { SessionId = alice.Id, PlayMethod = PlayMethod.DirectPlay });
        }
        else
        {
            await _manager.OnPlaybackProgress(new PlaybackProgressInfo { SessionId = alice.Id, PlayMethod = PlayMethod.DirectPlay });
        }

        alice.StopAutomaticProgress();
        Assert.Null(alice.TranscodingInfo);
        Assert.Same(bobInfo, bob.TranscodingInfo);
    }

    private (TranscodingInfo Alice, TranscodingInfo Bob) Report()
    {
        var alice = new TranscodingInfo { VideoCodec = "h264" };
        var bob = new TranscodingInfo { VideoCodec = "hevc" };
        _manager.ReportTranscodingInfo(_alice.Id, Device, alice);
        _manager.ReportTranscodingInfo(_bob.Id, Device, bob);
        return (alice, bob);
    }

    private async Task<(SessionInfo Alice, SessionInfo Bob)> CreateSessionsAsync(bool aliceIsMostRecent)
    {
        var alice = await _manager.LogSessionActivity("test", "1.0", Device, Device, "127.0.0.1", _alice);
        var bob = await _manager.LogSessionActivity("test", "1.0", Device, Device, "127.0.0.1", _bob);
        Assert.NotSame(alice, bob);
        Assert.NotEqual(alice.Id, bob.Id);

        // The session list is ordered by activity, so a lookup by device alone would pick this one.
        (aliceIsMostRecent ? alice : bob).LastActivityDate = DateTime.UtcNow.AddMinutes(1);
        return (alice, bob);
    }
}
