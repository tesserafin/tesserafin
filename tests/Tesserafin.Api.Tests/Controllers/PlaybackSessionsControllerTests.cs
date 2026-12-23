using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Api.Constants;
using Tesserafin.Api.Controllers;
using Tesserafin.Api.Models.PlaybackSessionDtos;
using Tesserafin.Api.Results;
using Tesserafin.Common.Extensions;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.LiveTv;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Net.PlaybackCredentials;
using Tesserafin.Controller.Session;
using Tesserafin.Data.Entities;
using Tesserafin.MediaEncoding.Playback;
using Tesserafin.MediaEncoding.Tests.Playback;
using Tesserafin.Model.Dto;
using Tesserafin.Model.MediaInfo;
using Tesserafin.Playback.Decision;
using Xunit;

namespace Tesserafin.Api.Tests.Controllers;

/// <summary>
/// The playback session protocol on a real session manager: what is planned for a request, who may use a
/// session, what a replaced or refused one leaves behind, and what the log says about it.
/// </summary>
public sealed class PlaybackSessionsControllerTests : IDisposable
{
    private const string AttemptId = "attempt-7f3a";
    private const string PlaySessionId = "play-session-1";

    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _itemId = Guid.NewGuid();
    private readonly Mock<IPlaybackSessionPlanner> _planner = new();
    private readonly Mock<IItemAccessService> _items = new();
    private readonly Mock<IUserManager> _users = new();
    private readonly Mock<IMediaSourceManager> _mediaSources = new();
    private readonly Mock<IRecordingsManager> _recordings = new();
    private readonly Mock<ITranscodeManager> _transcodes = new();
    private readonly Mock<ITranscodeOwnedStop> _stops;
    private readonly Mock<IPlaybackCredentialService> _credentials = new();
    private readonly Mock<IOwnedPlaySessionRevocation> _revocations;
    private readonly RecordingLogger _logger = new();
    private readonly PlaybackSessionManager _manager;

    private PlaybackSessionRequest? _planned;

    public PlaybackSessionsControllerTests()
    {
        _stops = _transcodes.As<ITranscodeOwnedStop>();
        _revocations = _credentials.As<IOwnedPlaySessionRevocation>();
        _manager = new PlaybackSessionManager(_transcodes.Object, _mediaSources.Object, Mock.Of<IDeviceLoggedOutSource>(), NullLogger<PlaybackSessionManager>.Instance);
        _users.Setup(m => m.GetUserById(It.IsAny<Guid>())).Returns(new User("test", "auth", "reset"));
        Offer(new Movie { Id = _itemId }, new MediaSourceInfo { Id = "film" });
        Plan(SampleSessions.DirectPlay);
    }

    public void Dispose() => _manager.Dispose();

    // ---- What is planned ----

    [Fact]
    public async Task Create_PlansWhatTheClientAsksForWithWhatTheServerKnows()
    {
        var request = Request() with { MediaSourceId = "film" };

        var response = ResponseOf(await Controller().CreatePlaybackSession(request));

        Assert.NotNull(_planned);
        Assert.Equal(MediaKind.Video, _planned.Kind);
        Assert.Equal(_itemId, _planned.ItemId);
        Assert.Equal(_userId, _planned.UserId);
        Assert.Equal("caller-device", _planned.DeviceId);
        Assert.Equal(["film"], _planned.MediaSources.Select(source => source.Id));
        Assert.Equal("film", _planned.MediaSourceId);
        Assert.Same(request.Capabilities, _planned.Capabilities);
        Assert.Same(request.Constraints, _planned.Constraints);
        Assert.Null(_planned.LiveStreamId);

        var session = Assert.Single(_manager.GetAll());
        Assert.Equal(session.Id.Value, response.Id);
        Assert.Same(_planned, session.Request);
        Assert.Equal(PlaySessionId, session.PlaySessionId);
        Assert.Equal(PlaybackMethod.DirectPlay, response.Method);
    }

    /// <summary>
    /// A folder has nothing to play. The sources are not even asked for: only a video and a track have any.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Fact]
    public async Task Create_ForAnItemThatIsNeitherAVideoNorATrack_PlansOnNoSource()
    {
        Offer(new Folder { Id = _itemId });

        await Controller().CreatePlaybackSession(Request());

        Assert.NotNull(_planned);
        Assert.Empty(_planned.MediaSources);
        _mediaSources.Verify(
            m => m.GetPlaybackMediaSources(It.IsAny<BaseItem>(), It.IsAny<User>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Create_WithoutAPlan_ReturnsUnprocessableEntityWithTheReason()
    {
        Plan(null, LocalMediaRefusal.ToneMappingUnavailable);

        var result = await Controller().CreatePlaybackSession(Request());

        var problem = Assert.IsType<ProblemDetails>(Assert.IsType<UnprocessableEntityObjectResult>(result.Result).Value);
        Assert.Equal("ToneMappingUnavailable", problem.Extensions["reason"]);
        Assert.Empty(_manager.GetAll());
    }

    [Fact]
    public async Task Create_ForAnItemTheUserDoesNotSee_Throws()
    {
        _items.Setup(m => m.GetVisibleItemById<BaseItem>(_itemId, It.IsAny<User>())).Returns((BaseItem?)null);

        await Assert.ThrowsAsync<ResourceNotFoundException>(() => Controller().CreatePlaybackSession(Request()));
    }

    // ---- The live stream of a session ----

    [Fact]
    public async Task Create_ForAChannel_PlansOnTheStreamItOpensAndHoldsIt()
    {
        OfferChannel(_itemId, "live-1");

        await Controller().CreatePlaybackSession(Request());

        Assert.NotNull(_planned);
        Assert.Equal("live-1", Assert.Single(_planned.MediaSources).LiveStreamId);
        Assert.Equal("live-1", Assert.Single(_manager.GetAll()).Request.LiveStreamId);
    }

    /// <summary>
    /// A recording still being written is read as a stream of its own; the finished one is a video like
    /// another.
    /// </summary>
    /// <param name="stillRecording">Whether the file is still being written.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_ForARecording_OpensAStreamOnlyWhileItIsWritten(bool stillRecording)
    {
        const string Path = "/recordings/news.ts";
        var recording = new ActiveRecordingInfo { Path = Path };
        Offer(new Video { Id = _itemId, Path = Path }, new MediaSourceInfo { Id = "file" });
        _recordings.Setup(m => m.GetActiveRecordingInfo(Path)).Returns(stillRecording ? recording : null);
        _mediaSources
            .Setup(m => m.OpenRecordingStream(recording, _itemId.ToString("N"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(LiveSource("live-1"));

        await Controller().CreatePlaybackSession(Request());

        Assert.NotNull(_planned);
        Assert.Equal(stillRecording ? "live-1" : null, Assert.Single(_planned.MediaSources).LiveStreamId);
        Assert.Equal(stillRecording ? "live-1" : null, _planned.LiveStreamId);
    }

    [Fact]
    public async Task Create_WithoutAPlan_ClosesTheStreamItOpened()
    {
        OfferChannel(_itemId, "live-1");
        Plan(null);

        await Controller().CreatePlaybackSession(Request());

        _mediaSources.Verify(m => m.CloseLiveStream("live-1"), Times.Once);
    }

    [Fact]
    public async Task Replace_OnTheSameChannel_PlansOnTheStreamTheSessionHolds()
    {
        OfferChannel(_itemId, "live-1");
        var id = await CreateSession();
        OfferChannel(_itemId, "live-2");
        _mediaSources.Setup(m => m.GetLiveStream("live-1", It.IsAny<CancellationToken>())).ReturnsAsync(LiveSource("live-1"));

        ResponseOf(await Controller().ReplacePlaybackSession(id, ReplaceRequest()));
        Assert.Equal("live-1", _manager.Get(id)?.Request.LiveStreamId);

        // Refused: the session plays on, on the stream it holds.
        Plan(null);
        Assert.IsType<UnprocessableEntityObjectResult>((await Controller().ReplacePlaybackSession(id, ReplaceRequest())).Result);

        Assert.Equal("live-1", _manager.Get(id)?.Request.LiveStreamId);
        _mediaSources.Verify(m => m.OpenLiveStream(It.IsAny<LiveStreamRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        _mediaSources.Verify(m => m.CloseLiveStream(It.IsAny<string>()), Times.Never);
    }

    /// <summary>
    /// The stream a session holds belongs to its channel, so another channel gets one of its own. So does
    /// the same channel once its stream is gone.
    /// </summary>
    /// <param name="sameChannel">Whether the session stays on its channel.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Replace_WhenTheHeldStreamDoesNotServe_OpensAnother(bool sameChannel)
    {
        OfferChannel(_itemId, "live-1");
        var id = await CreateSession();
        var next = sameChannel ? _itemId : Guid.NewGuid();
        OfferChannel(next, "live-2");
        if (!sameChannel)
        {
            _mediaSources.Setup(m => m.GetLiveStream("live-1", It.IsAny<CancellationToken>())).ReturnsAsync(LiveSource("live-1"));
        }

        // Refused: the stream opened for the request goes with it.
        Plan(null);
        Assert.IsType<UnprocessableEntityObjectResult>((await Controller().ReplacePlaybackSession(id, ReplaceRequest() with { ItemId = next })).Result);
        _mediaSources.Verify(m => m.CloseLiveStream("live-2"), Times.Once);
        Assert.Equal("live-1", _manager.Get(id)?.Request.LiveStreamId);

        Plan(SampleSessions.Transcode);
        ResponseOf(await Controller().ReplacePlaybackSession(id, ReplaceRequest() with { ItemId = next }));
        Assert.Equal("live-2", _manager.Get(id)?.Request.LiveStreamId);
    }

    // ---- Replacing ----

    [Fact]
    public async Task Replace_PlansTheSessionAgain()
    {
        var id = await CreateSession();
        Plan(SampleSessions.Transcode);

        var response = ResponseOf(await Controller().ReplacePlaybackSession(id, ReplaceRequest()));

        Assert.Equal(id.Value, response.Id);
        Assert.Equal(PlaybackMethod.Transcode, response.Method);
        Assert.Same(SampleSessions.Transcode, _manager.Get(id)?.Plan);
    }

    [Fact]
    public async Task Replace_WithoutAPlan_LeavesTheSessionAsItWas()
    {
        var id = await CreateSession();
        var before = _manager.Get(id);
        Plan(null);

        var result = await Controller().ReplacePlaybackSession(id, ReplaceRequest());

        Assert.IsType<UnprocessableEntityObjectResult>(result.Result);
        Assert.Equal(before, _manager.Get(id));
    }

    /// <summary>
    /// A session can end while its replacement is planned. The stream opened for it has nobody to close it
    /// later.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Fact]
    public async Task Replace_WhenTheSessionEndsMeanwhile_ReturnsNotFoundAndClosesTheStreamItOpened()
    {
        var id = await CreateSession();
        OfferChannel(_itemId, "live-1");
        Plan(SampleSessions.Transcode, whilePlanning: () => _manager.Delete(id));

        var result = await Controller().ReplacePlaybackSession(id, ReplaceRequest());

        Assert.IsType<NotFoundResult>(result.Result);
        Assert.Empty(_manager.GetAll());
        _mediaSources.Verify(m => m.CloseLiveStream("live-1"), Times.Once);
    }

    /// <summary>
    /// The output of a job is named after the play session, not after the plan: what was written for one
    /// plan must be gone before the next is served. Only the owner's jobs: another user can choose the same
    /// play session id.
    /// </summary>
    /// <param name="action">How the session changes.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Theory]
    [InlineData("create again")]
    [InlineData("replace")]
    [InlineData("delete")]
    public async Task ChangingASession_StopsTheJobsOfItsOwner(string action)
    {
        var id = await CreateSession();
        _stops.Invocations.Clear();
        Func<TranscodingJob, bool>? stopped = null;
        _stops
            .Setup(m => m.StopTranscodingJobs(PlaySessionId, It.IsAny<Func<TranscodingJob, bool>>()))
            .Callback<string, Func<TranscodingJob, bool>>((_, isOwn) => stopped = isOwn)
            .Returns(Task.CompletedTask);

        switch (action)
        {
            case "create again":
                Assert.Equal(id, await CreateSession());
                break;
            case "replace":
                ResponseOf(await Controller().ReplacePlaybackSession(id, ReplaceRequest()));
                break;
            default:
                Assert.IsType<NoContentResult>(await Controller().DeletePlaybackSession(id));
                break;
        }

        Assert.NotNull(stopped);
        Assert.True(stopped(JobOf(_userId)));
        Assert.False(stopped(JobOf(Guid.NewGuid())));

        static TranscodingJob JobOf(Guid user) => new(NullLogger<TranscodingJob>.Instance) { UserId = user };
    }

    // ---- Ending ----

    [Fact]
    public async Task Delete_EndsTheSessionAndTheCapabilitiesOfItsOwner()
    {
        var id = await CreateSession();

        Assert.IsType<NoContentResult>(await Controller().DeletePlaybackSession(id));

        Assert.Null(_manager.Get(id));
        _revocations.Verify(m => m.RevokePlaySession(PlaySessionId, _userId, null), Times.Once);
        _credentials.Verify(m => m.RevokePlaySession(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Delete_AfterTheSessionExpired_ReturnsNotFoundAndSaysSo()
    {
        var id = await CreateSession();
        Assert.Equal(1, _manager.SweepExpired(DateTimeOffset.UtcNow.AddDays(1)));
        _logger.Entries.Clear();
        _logger.Scopes.Clear();

        Assert.IsType<NotFoundResult>(await Controller().DeletePlaybackSession(id));

        // No attempt scope: a session that is gone has no attempt id to name.
        AssertAlreadyGone(id);
        Assert.Empty(_logger.Scopes);
    }

    [Fact]
    public async Task Delete_WhenTheSessionEndsMeanwhile_ReturnsNotFoundAndSaysSo()
    {
        var session = SampleSessions.Session(SampleSessions.Request(_userId), playSessionId: PlaySessionId);
        var manager = new Mock<IPlaybackSessionManager>();
        manager.Setup(m => m.Get(session.Id)).Returns(session);
        manager.Setup(m => m.Delete(session.Id)).Returns(false);

        Assert.IsType<NotFoundResult>(await Controller(manager: manager.Object).DeletePlaybackSession(session.Id));

        AssertAlreadyGone(session.Id);
    }

    // ---- Who may use a session ----

    /// <summary>
    /// A session is its owner's and the administrators'. The user the body of a request names is the
    /// caller's to choose, and counts for nothing here.
    /// </summary>
    /// <param name="administrator">Whether the caller is an administrator.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASessionOfAnotherUser_IsForAdministratorsOnly(bool administrator)
    {
        var id = await CreateSession();
        var controller = Controller(Guid.NewGuid(), administrator);

        var stream = controller.GetPlaybackSessionStream(id).Result;
        var replaced = (await controller.ReplacePlaybackSession(id, ReplaceRequest())).Result;
        var deleted = await controller.DeletePlaybackSession(id);

        if (administrator)
        {
            Assert.IsAssignableFrom<OkObjectResult>(stream);
            Assert.IsAssignableFrom<OkObjectResult>(replaced);
            Assert.IsType<NoContentResult>(deleted);
        }
        else
        {
            Assert.IsType<ForbidResult>(stream);
            Assert.IsType<ForbidResult>(replaced);
            Assert.IsType<ForbidResult>(deleted);
            Assert.NotNull(_manager.Get(id));
        }
    }

    [Fact]
    public async Task AnUnknownSession_IsNotFound()
    {
        var id = PlaybackSessionId.NewId();

        Assert.IsType<NotFoundResult>(Controller().GetPlaybackSessionStream(id).Result);
        Assert.IsType<NotFoundResult>((await Controller().ReplacePlaybackSession(id, ReplaceRequest())).Result);
        Assert.IsType<NotFoundResult>(await Controller().DeletePlaybackSession(id));
        Assert.Null(_planned);
    }

    // ---- Reading where the stream is ----

    [Fact]
    public async Task GetStream_NegativeStart_ReturnsBadRequest()
        => Assert.IsType<BadRequestObjectResult>(Controller().GetPlaybackSessionStream(await CreateSession(), startTimeTicks: -1).Result);

    [Fact]
    public async Task GetStream_WithoutAPlaySessionId_ReturnsConflict()
        => Assert.IsType<ConflictObjectResult>(Controller().GetPlaybackSessionStream(await CreateSession(playSessionId: null)).Result);

    [Fact]
    public async Task GetStream_ForACallerWithoutAToken_IsForbidden()
        => Assert.IsType<ForbidResult>(Controller(token: null).GetPlaybackSessionStream(await CreateSession()).Result);

    // ---- What the log says ----

    /// <summary>
    /// Every request of one attempt is logged under the attempt id its client gave when it created the
    /// session, whether the request repeats it or not.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Fact]
    public async Task TheRequestsOfASession_AreLoggedUnderItsAttempt()
    {
        var id = await CreateSession(attemptId: AttemptId);
        var created = Assert.Single(_logger.Entries);
        Assert.Contains("created", created.Message, StringComparison.Ordinal);
        Assert.Equal(id, created.Properties["SessionId"]);
        Assert.Equal(PlaybackMethod.DirectPlay, created.Properties["PlayMethod"]);
        AssertInAttempt(created);

        Plan(SampleSessions.Transcode);
        ResponseOf(await Controller().ReplacePlaybackSession(id, ReplaceRequest()));
        var replaced = _logger.Entries[^1];
        Assert.Contains("replaced", replaced.Message, StringComparison.Ordinal);
        Assert.Equal(id, replaced.Properties["SessionId"]);
        Assert.Equal(PlaybackMethod.DirectPlay, replaced.Properties["OldPlayMethod"]);
        Assert.Equal(PlaybackMethod.Transcode, replaced.Properties["NewPlayMethod"]);
        Assert.Equal(AttemptId, replaced.Properties["PlaybackAttemptId"]);

        Assert.IsType<NoContentResult>(await Controller().DeletePlaybackSession(id));
        var deleted = _logger.Entries[^1];
        Assert.Contains("deleted", deleted.Message, StringComparison.Ordinal);
        Assert.Equal(id.Value.ToString("N"), Assert.IsType<string>(deleted.Properties["SessionId"]));
        AssertInAttempt(deleted);

        Assert.Equal(3, _logger.Entries.Count);

        static void AssertInAttempt(RecordingLogger.Entry entry)
        {
            Assert.Equal(AttemptId, entry.Properties["PlaybackAttemptId"]);
            Assert.Contains(entry.Scopes, scope => scope is IEnumerable<KeyValuePair<string, object>> pairs
                && pairs.Contains(new KeyValuePair<string, object>("PlaybackAttemptId", AttemptId)));
        }
    }

    private void AssertAlreadyGone(PlaybackSessionId id)
    {
        var entry = Assert.Single(_logger.Entries);
        Assert.Contains("already gone", entry.Message, StringComparison.Ordinal);
        Assert.Equal(id.Value.ToString("N"), Assert.IsType<string>(entry.Properties["SessionId"]));
    }

    private static PlaybackSessionResponse ResponseOf(ActionResult<PlaybackSessionResponse> result)
        => Assert.IsType<PlaybackSessionResponse>(Assert.IsType<OkResult<PlaybackSessionResponse>>(result.Result).Value);

    private async Task<PlaybackSessionId> CreateSession(string? playSessionId = PlaySessionId, string? attemptId = null)
    {
        var request = Request() with { PlaySessionId = playSessionId, PlaybackAttemptId = attemptId };
        return new PlaybackSessionId(ResponseOf(await Controller().CreatePlaybackSession(request)).Id);
    }

    private CreatePlaybackSessionRequest Request()
        => new(_itemId, _userId, Capabilities(), SampleSessions.Request().Constraints, PlaySessionId: PlaySessionId);

    private ReplacePlaybackSessionRequest ReplaceRequest()
        => new(_itemId, _userId, Capabilities(), SampleSessions.Request().Constraints);

    private static ClientCapabilities Capabilities()
        => new(
            new DecodeCapabilities([new DecodeProfile(MediaKind.Video, ["mp4"], ["h264"], ["aac"])], [], [], [], SupportsHls: false, SupportsDash: false),
            []);

    private static MediaSourceInfo LiveSource(string liveStreamId) => new() { Id = "tuner", LiveStreamId = liveStreamId };

    private void Offer(BaseItem item, params MediaSourceInfo[] sources)
    {
        _items.Setup(m => m.GetVisibleItemById<BaseItem>(item.Id, It.IsAny<User>())).Returns(item);
        _mediaSources
            .Setup(m => m.GetPlaybackMediaSources(item, It.IsAny<User>(), true, true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(sources);
    }

    /// <summary>
    /// Makes an item a channel whose tuner answers the next opening with the given stream.
    /// </summary>
    private void OfferChannel(Guid itemId, string liveStreamId)
    {
        Offer(new LiveTvChannel { Id = itemId }, new MediaSourceInfo { Id = "tuner", RequiresOpening = true, OpenToken = "open" });
        _mediaSources
            .Setup(m => m.OpenLiveStream(It.IsAny<LiveStreamRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveStreamResponse(LiveSource(liveStreamId)));
    }

    /// <summary>
    /// Makes the planner answer every request with the given plan, or refuse it.
    /// </summary>
    private void Plan(PlaybackPlan? plan, LocalMediaRefusal refusal = LocalMediaRefusal.None, Action? whilePlanning = null)
        => _planner
            .Setup(m => m.Plan(It.IsAny<PlaybackSessionRequest>(), out refusal))
            .Callback((PlaybackSessionRequest request, out LocalMediaRefusal reason) =>
            {
                _planned = request;
                reason = refusal;
                whilePlanning?.Invoke();
            })
            .Returns(plan);

    private PlaybackSessionsController Controller(Guid? caller = null, bool administrator = false, string? token = "caller-token", IPlaybackSessionManager? manager = null)
    {
        List<Claim> claims =
        [
            new(InternalClaimTypes.UserId, (caller ?? _userId).ToString()),
            new(InternalClaimTypes.DeviceId, "caller-device"),
            new(ClaimTypes.Role, administrator ? UserRoles.Administrator : UserRoles.User),
        ];
        if (token is not null)
        {
            claims.Add(new Claim(InternalClaimTypes.Token, token));
        }

        return new PlaybackSessionsController(
            _planner.Object,
            manager ?? _manager,
            _items.Object,
            _users.Object,
            _mediaSources.Object,
            _recordings.Object,
            _transcodes.Object,
            _credentials.Object,
            _logger)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) },
            },
        };
    }

    /// <summary>
    /// Keeps each line with its named properties and the scopes that were open when it was written.
    /// </summary>
    private sealed class RecordingLogger : ILogger<PlaybackSessionsController>
    {
        private readonly List<object> _open = [];

        public List<object> Scopes { get; } = [];

        public List<Entry> Entries { get; } = [];

        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull
        {
            Scopes.Add(state);
            _open.Add(state);
            return new Scope(() => _open.Remove(state));
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var properties = state as IEnumerable<KeyValuePair<string, object?>> ?? [];
            Entries.Add(new Entry(formatter(state, exception), properties.ToDictionary(p => p.Key, p => p.Value), [.. _open]));
        }

        public sealed record Entry(string Message, Dictionary<string, object?> Properties, IReadOnlyList<object> Scopes);

        private sealed class Scope(Action close) : IDisposable
        {
            public void Dispose() => close();
        }
    }
}
