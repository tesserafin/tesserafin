using System;
using System.Globalization;
using System.IO;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Tesserafin.Api.Constants;
using Tesserafin.Api.Controllers;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Data.Entities;
using Tesserafin.MediaEncoding.Playback;
using Tesserafin.MediaEncoding.Tests.Playback;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Model.MediaInfo;
using Xunit;

namespace Tesserafin.Api.Tests.Controllers;

/// <summary>
/// The session file route checks again, on every request, that the owner still sees the media it serves -
/// including an alternate version, which is its own item with its own access rules.
/// </summary>
public sealed class PlaybackSessionFilesControllerTests : IDisposable
{
    private const string PlaySession = "ps-version";
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _filmId = Guid.NewGuid();
    private readonly Guid _versionId = Guid.NewGuid();
    private readonly string _versionPath = Path.GetTempFileName();
    private readonly PlaybackSessionId _sessionId = new(Guid.NewGuid());
    private readonly Mock<IItemAccessService> _access = new();
    private readonly User _owner;

    public PlaybackSessionFilesControllerTests()
    {
        File.WriteAllBytes(_versionPath, new byte[64]);
        _owner = new User("owner", "Default", "Default") { Id = _ownerId };
        _access.Setup(a => a.GetVisibleItemById<BaseItem>(_filmId, It.IsAny<User>())).Returns(new Movie { Id = _filmId });
    }

    private string VersionSourceId => _versionId.ToString("N", CultureInfo.InvariantCulture);

    public void Dispose() => File.Delete(_versionPath);

    [Fact]
    public void A_visible_alternate_version_is_served()
    {
        _access.Setup(a => a.GetVisibleItemById<BaseItem>(_versionId, It.IsAny<User>())).Returns(new Movie { Id = _versionId });

        var result = Controller().GetPlaybackSessionFile(_sessionId, _filmId, VersionSourceId, PlaySession);

        Assert.IsType<PhysicalFileResult>(result);
    }

    [Fact]
    public void An_alternate_version_no_longer_visible_is_refused_although_the_film_still_is()
    {
        _access.Setup(a => a.GetVisibleItemById<BaseItem>(_versionId, It.IsAny<User>())).Returns((BaseItem?)null);

        var result = Controller().GetPlaybackSessionFile(_sessionId, _filmId, VersionSourceId, PlaySession);

        Assert.IsType<NotFoundResult>(result);
    }

    private PlaybackSessionFilesController Controller()
    {
        var source = new MediaSourceInfo
        {
            Id = VersionSourceId,
            Path = _versionPath,
            Protocol = MediaProtocol.File,
            VideoType = VideoType.VideoFile,
            Container = "mp4",
        };
        var plan = SampleSessions.DirectPlay with { Execution = SampleSessions.DirectPlay.Execution with { SourceId = VersionSourceId } };
        var session = SampleSessions.Session(SampleSessions.Request(_ownerId, _filmId, sources: source), plan, PlaySession) with { Id = _sessionId };

        var manager = new Mock<IPlaybackSessionManager>();
        manager.Setup(m => m.Get(_sessionId)).Returns(session);

        var users = new Mock<IUserManager>();
        users.Setup(u => u.GetUserById(_ownerId)).Returns(_owner);

        var identity = new ClaimsIdentity("test");
        identity.AddClaim(new Claim(InternalClaimTypes.UserId, _ownerId.ToString("N", CultureInfo.InvariantCulture)));
        identity.AddClaim(new Claim(ClaimTypes.Role, UserRoles.User));

        return new PlaybackSessionFilesController(new Tesserafin.Api.Helpers.PlaybackSessionDeliveryGuard(manager.Object, users.Object, _access.Object))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } },
        };
    }
}
