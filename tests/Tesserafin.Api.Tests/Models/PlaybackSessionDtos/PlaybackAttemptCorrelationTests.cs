using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Api.Middleware;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Session;
using Tesserafin.MediaEncoding.Playback;
using Tesserafin.MediaEncoding.Tests.Playback;
using Xunit;

namespace Tesserafin.Api.Tests.Models.PlaybackSessionDtos;

/// <summary>
/// One playback attempt spans several HTTP requests: a create, a track change, a retry, a delete. Its
/// <c>PlaybackAttemptId</c>, which the client gives, stays the same across all of them; the
/// <c>RequestId</c>, which the server gives, is another one each time.
/// </summary>
public sealed class PlaybackAttemptCorrelationTests : IDisposable
{
    private const string AttemptId = "attempt-7f3a";

    private readonly PlaybackSessionManager _manager = new(
        Mock.Of<ITranscodeManager>(),
        Mock.Of<IMediaSourceManager>(),
        Mock.Of<IDeviceLoggedOutSource>(),
        NullLogger<PlaybackSessionManager>.Instance);

    public void Dispose() => _manager.Dispose();

    [Fact]
    public async Task OneAttempt_AcrossRequestsAndARetry_KeepsOneAttemptIdAndManyRequestIds()
    {
        var requestIds = new List<string>();

        var created = await SimulateRequest(requestIds, () => Create("play-session-1", AttemptId));
        var retried = await SimulateRequest(requestIds, () => Create("play-session-1", AttemptId));
        var replaced = await SimulateRequest(requestIds, () => _manager.Replace(created.Id, SampleSessions.Request(), SampleSessions.Transcode, AttemptId));

        Assert.Equal([AttemptId, AttemptId, AttemptId], new[] { created, retried, replaced }.Select(session => session?.PlaybackAttemptId));
        Assert.Equal(3, requestIds.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(AttemptId, requestIds);
    }

    [Fact]
    public void TwoDistinctAttempts_CarryDifferentAttemptIds()
    {
        var first = Create("play-session-1", "attempt-one");
        var second = Create("play-session-2", "attempt-two");

        Assert.Equal("attempt-one", first.PlaybackAttemptId);
        Assert.Equal("attempt-two", second.PlaybackAttemptId);
        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public void ClientThatNeverSendsTheField_PlaysNormallyWithANullAttemptId()
        => Assert.Null(Create("play-session-1", null).PlaybackAttemptId);

    private PlaybackSession Create(string playSessionId, string? attemptId)
        => _manager.Create(SampleSessions.Request(), SampleSessions.DirectPlay, playSessionId, attemptId);

    /// <summary>
    /// Runs <paramref name="serverWork"/> inside an HTTP request of its own and keeps the
    /// <c>RequestId</c> the middleware gave it.
    /// </summary>
    private static async Task<T> SimulateRequest<T>(List<string> requestIds, Func<T> serverWork)
    {
        T? result = default;
        var middleware = new RequestCorrelationMiddleware(
            ctx =>
            {
                requestIds.Add(RequestCorrelation.Get(ctx)!);
                result = serverWork();
                return Task.CompletedTask;
            },
            NullLogger<RequestCorrelationMiddleware>.Instance);

        await middleware.Invoke(new DefaultHttpContext()).ConfigureAwait(false);
        return result!;
    }
}
